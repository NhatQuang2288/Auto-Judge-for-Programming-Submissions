// Bài mẫu SUM – sai 1 test (WA): dùng int nên tràn số ở test lớn (Test05).
#include <iostream>
int main() {
    int n;
    std::cin >> n;
    int s = 0;
    for (int i = 0; i < n; ++i) {
        int x;
        std::cin >> x;
        s = (int)((unsigned)s + (unsigned)x); // cộng có tràn (không phải UB) để kết quả xác định
    }
    std::cout << s << '\n';
    return 0;
}
