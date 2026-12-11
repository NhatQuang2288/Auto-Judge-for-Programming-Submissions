// Bài mẫu SUM – lỗi khi chạy (RE): chia cho 0 rồi truy cập ngoài mảng.
#include <cstdio>
#include <iostream>
int a[10];
int main() {
    int n;
    std::cin >> n;
    volatile int zero = 0;
    int q = n / zero;               // x86-64: ngắt "chia số nguyên cho 0" (0xC0000094 trên Windows)
    volatile int idx = 100000000 + q;
    a[idx] = 1;                     // ARM64 không ngắt khi chia 0 → truy cập ngoài mảng (access violation)
    std::printf("%d\n", a[idx]);
    return 0;
}
