// Bài mẫu SUM – lời giải đúng (AC): dùng long long để không tràn số.
#include <iostream>
int main() {
    std::ios::sync_with_stdio(false);
    std::cin.tie(nullptr);
    int n;
    std::cin >> n;
    long long s = 0;
    for (int i = 0; i < n; ++i) {
        long long x;
        std::cin >> x;
        s += x;
    }
    std::cout << s << '\n';
    return 0;
}
