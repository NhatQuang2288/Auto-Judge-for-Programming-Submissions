/*
 * nqrun – chạy chương trình thí sinh với giới hạn tài nguyên trên macOS
 * (vai trò tương đương Windows Job Object trong NQJudge).
 *
 * Cách dùng:
 *   nqrun [--cpu-ms N] [--wall-ms N] [--mem BYTES] [--nproc N] [--fsize BYTES]
 *         [--stdin FILE] [--stdout FILE] [--stderr FILE] [--cwd DIR]
 *         [--sandbox PROFILE] --result FILE -- chương_trình [tham số...]
 *
 * Cơ chế:
 *  - fork → tiến trình con tự đặt nhóm tiến trình riêng (setpgid) để kill được cả cây,
 *    đặt rlimit (CPU dự phòng, kích thước file output, số tiến trình, stack, core) rồi exec.
 *    Nếu có --sandbox: exec qua /usr/bin/sandbox-exec (chặn mạng / ghi file / fork...).
 *  - Lỗi exec được báo về qua pipe CLOEXEC → phân biệt "không chạy được" với "chạy rồi lỗi".
 *  - Tiến trình cha lấy mẫu mỗi 5 ms bằng proc_pid_rusage: thời gian CPU (user + system)
 *    và bộ nhớ (phys_footprint); vượt giới hạn CPU / wall-clock / bộ nhớ → SIGKILL cả nhóm.
 *  - Kết thúc: wait4 cho thời gian CPU chính xác (µs) và ru_maxrss; ghi kết quả dạng key=value.
 *  - Nhận SIGTERM/SIGINT/SIGHUP (app chấm hủy) hoặc app chấm chết (getppid() == 1) → kill con.
 */
#include <errno.h>
#include <fcntl.h>
#include <libproc.h>
#include <mach/mach_time.h>
#include <signal.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/resource.h>
#include <sys/stat.h>
#include <sys/time.h>
#include <sys/wait.h>
#include <time.h>
#include <unistd.h>

#define POLL_US 5000

static volatile sig_atomic_t g_stop = 0;
static void on_signal(int sig) { (void)sig; g_stop = 1; }

static long long now_us(void) {
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return (long long)ts.tv_sec * 1000000LL + ts.tv_nsec / 1000;
}

static int open_or_null(const char *path, int flags) {
    int fd = open(path ? path : "/dev/null", flags, 0644);
    if (fd < 0 && path) fd = -1;
    return fd;
}

static void set_limit(int resource, rlim_t value) {
    struct rlimit rl = { value, value };
    setrlimit(resource, &rl);
}

/* Ghi chuỗi đã bỏ ký tự xuống dòng (giá trị trong file kết quả nằm trên một dòng). */
static void write_clean(FILE *f, const char *s) {
    for (; s && *s; s++) fputc((*s == '\n' || *s == '\r') ? ' ' : *s, f);
}

int main(int argc, char **argv) {
    long long cpu_ms = 0, wall_ms = 0, mem = 0, fsize = 0;
    int nproc = 0;
    const char *in = NULL, *out = NULL, *err = NULL, *cwd = NULL, *sandbox = NULL, *result = NULL;
    int i = 1;
    for (; i < argc; i++) {
        const char *a = argv[i];
        if (strcmp(a, "--") == 0) { i++; break; }
        if (i + 1 >= argc) { fprintf(stderr, "nqrun: thiếu giá trị cho %s\n", a); return 2; }
        const char *v = argv[++i];
        if (!strcmp(a, "--cpu-ms")) cpu_ms = atoll(v);
        else if (!strcmp(a, "--wall-ms")) wall_ms = atoll(v);
        else if (!strcmp(a, "--mem")) mem = atoll(v);
        else if (!strcmp(a, "--nproc")) nproc = atoi(v);
        else if (!strcmp(a, "--fsize")) fsize = atoll(v);
        else if (!strcmp(a, "--stdin")) in = v;
        else if (!strcmp(a, "--stdout")) out = v;
        else if (!strcmp(a, "--stderr")) err = v;
        else if (!strcmp(a, "--cwd")) cwd = v;
        else if (!strcmp(a, "--sandbox")) sandbox = v;
        else if (!strcmp(a, "--result")) result = v;
        else { fprintf(stderr, "nqrun: tham số lạ %s\n", a); return 2; }
    }
    if (i >= argc || !result) {
        fprintf(stderr, "cách dùng: nqrun [tùy chọn] --result FILE -- chương_trình [tham số...]\n");
        return 2;
    }
    char **prog = &argv[i];

    FILE *rf = fopen(result, "w");
    if (!rf) { perror("nqrun: không ghi được file kết quả"); return 2; }

    int fd_in = open_or_null(in, O_RDONLY);
    int fd_out = open_or_null(out, O_WRONLY | O_CREAT | O_TRUNC);
    int fd_err = open_or_null(err, O_WRONLY | O_CREAT | O_TRUNC);
    if (fd_in < 0 || fd_out < 0 || fd_err < 0) {
        fprintf(rf, "status=start_failed\nerror=Không mở được file stdin/stdout/stderr: ");
        write_clean(rf, strerror(errno));
        fputc('\n', rf);
        fclose(rf);
        return 0;
    }

    int errpipe[2];
    if (pipe(errpipe) != 0) { perror("pipe"); return 2; }
    fcntl(errpipe[0], F_SETFD, FD_CLOEXEC);
    fcntl(errpipe[1], F_SETFD, FD_CLOEXEC);

    struct sigaction sa;
    memset(&sa, 0, sizeof sa);
    sa.sa_handler = on_signal;
    sigaction(SIGTERM, &sa, NULL);
    sigaction(SIGINT, &sa, NULL);
    sigaction(SIGHUP, &sa, NULL);

    long long start = now_us();
    pid_t pid = fork();
    if (pid < 0) {
        fprintf(rf, "status=start_failed\nerror=fork thất bại: ");
        write_clean(rf, strerror(errno));
        fputc('\n', rf);
        fclose(rf);
        return 0;
    }

    if (pid == 0) {
        /* ===== Tiến trình con ===== */
        setpgid(0, 0);
        signal(SIGTERM, SIG_DFL);
        signal(SIGINT, SIG_DFL);
        signal(SIGHUP, SIG_DFL);
        signal(SIGPIPE, SIG_DFL);
        dup2(fd_in, 0);
        dup2(fd_out, 1);
        dup2(fd_err, 2);
        close(fd_in); close(fd_out); close(fd_err);
        if (cwd && chdir(cwd) != 0) goto fail;

        set_limit(RLIMIT_CORE, 0);
        /* CPU: chốt chặn phía kernel (SIGXCPU), dư 1 giây; cơ chế chính là lấy mẫu ở tiến trình cha. */
        if (cpu_ms > 0) set_limit(RLIMIT_CPU, (rlim_t)(cpu_ms / 1000 + 2));
        /* Mọi file tiến trình ghi (kể cả stdout đã chuyển hướng) không vượt fsize → SIGXFSZ. */
        if (fsize > 0) set_limit(RLIMIT_FSIZE, (rlim_t)fsize);
        /* nproc = 1: chặn fork/posix_spawn (RLIMIT_NPROC tính theo user, nên giá trị 1 luôn chặn). */
        if (nproc > 0) set_limit(RLIMIT_NPROC, (rlim_t)nproc);
        /* Stack của luồng chính: nâng soft limit lên bằng hard limit (macOS tối đa ~64 MB). */
        struct rlimit st;
        if (getrlimit(RLIMIT_STACK, &st) == 0) { st.rlim_cur = st.rlim_max; setrlimit(RLIMIT_STACK, &st); }

        if (sandbox) {
            int n = 0;
            while (prog[n]) n++;
            char **args = calloc((size_t)n + 4, sizeof(char *));
            args[0] = "sandbox-exec";
            args[1] = "-f";
            args[2] = (char *)sandbox;
            for (int k = 0; k < n; k++) args[3 + k] = prog[k];
            execv("/usr/bin/sandbox-exec", args);
        } else {
            execvp(prog[0], prog);
        }
    fail:;
        int e = errno;
        ssize_t w = write(errpipe[1], &e, sizeof e);
        (void)w;
        _exit(127);
    }

    /* ===== Tiến trình cha ===== */
    close(errpipe[1]);
    close(fd_in); close(fd_out); close(fd_err);
    setpgid(pid, pid); /* tránh race: đảm bảo nhóm đã được tạo trước khi kill(-pid) */

    int exec_errno = 0;
    ssize_t got = read(errpipe[0], &exec_errno, sizeof exec_errno);
    close(errpipe[0]);
    if (got == (ssize_t)sizeof exec_errno) {
        int status;
        waitpid(pid, &status, 0);
        fprintf(rf, "status=start_failed\nerror=Không chạy được %s: ", prog[0]);
        write_clean(rf, strerror(exec_errno));
        fputc('\n', rf);
        fclose(rf);
        return 0;
    }

    mach_timebase_info_data_t tb;
    mach_timebase_info(&tb);

    int status = 0;
    struct rusage ru;
    memset(&ru, 0, sizeof ru);
    int tle = 0, wall_tle = 0, mle = 0, cancelled = 0, killed = 0;
    long long peak = 0, cpu_poll_us = 0;

    for (;;) {
        pid_t r = wait4(pid, &status, WNOHANG, &ru);
        if (r == pid) break;
        if (r < 0 && errno != EINTR) break;

        struct rusage_info_v4 ri;
        if (proc_pid_rusage(pid, RUSAGE_INFO_V4, (rusage_info_t *)&ri) == 0) {
            /* ri_*_time tính theo đơn vị mach absolute time → đổi sang ns bằng timebase. */
            uint64_t ticks = ri.ri_user_time + ri.ri_system_time;
            cpu_poll_us = (long long)(ticks * tb.numer / tb.denom / 1000);
            long long fp = (long long)ri.ri_phys_footprint;
            if ((long long)ri.ri_lifetime_max_phys_footprint > fp) fp = (long long)ri.ri_lifetime_max_phys_footprint;
            if (fp > peak) peak = fp;
        }
        long long wall_us = now_us() - start;

        if (cpu_ms > 0 && cpu_poll_us > cpu_ms * 1000) tle = 1;
        else if (wall_ms > 0 && wall_us > wall_ms * 1000) wall_tle = 1;
        else if (mem > 0 && peak > mem) mle = 1;
        else if (g_stop || getppid() == 1) cancelled = 1;

        if (tle || wall_tle || mle || cancelled) {
            kill(-pid, SIGKILL);
            kill(pid, SIGKILL);
            killed = 1;
            while (wait4(pid, &status, 0, &ru) < 0 && errno == EINTR) {}
            break;
        }
        usleep(POLL_US);
    }
    long long wall_us = now_us() - start;
    kill(-pid, SIGKILL); /* dọn tiến trình con cháu còn sót trong nhóm */

    long long cpu_us = (long long)ru.ru_utime.tv_sec * 1000000LL + ru.ru_utime.tv_usec +
                       (long long)ru.ru_stime.tv_sec * 1000000LL + ru.ru_stime.tv_usec;
    if (cpu_poll_us > cpu_us) cpu_us = cpu_poll_us;
    if ((long long)ru.ru_maxrss > peak) peak = (long long)ru.ru_maxrss; /* macOS: ru_maxrss tính bằng byte */

    int sig = WIFSIGNALED(status) ? WTERMSIG(status) : 0;
    int exit_code = WIFEXITED(status) ? WEXITSTATUS(status) : 128 + sig;
    int ole = 0;
    if (!killed) {
        if (sig == SIGXCPU) tle = 1;
        if (sig == SIGXFSZ) ole = 1;
        /* Một số runtime (vd Python) bỏ qua SIGXFSZ và chỉ nhận lỗi EFBIG → kiểm tra kích thước stdout. */
        struct stat sb;
        if (fsize > 0 && out && stat(out, &sb) == 0 && sb.st_size >= fsize) ole = 1;
        if (cpu_ms > 0 && cpu_us > cpu_ms * 1000) tle = 1;
        if (mem > 0 && peak > mem) mle = 1;
    }

    const char *st = cancelled ? "cancelled"
                   : (tle || wall_tle) ? "tle"
                   : mle ? "mle"
                   : ole ? "ole"
                   : "exited";
    fprintf(rf, "status=%s\nwall_exceeded=%d\nexit_code=%d\nsignal=%d\ncpu_us=%lld\nwall_us=%lld\npeak_bytes=%lld\n",
            st, wall_tle, exit_code, sig, cpu_us, wall_us, peak);
    fclose(rf);
    return 0;
}
