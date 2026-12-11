// Bài mẫu SUM – cấp phát vector rất lớn (~1.6 GB) (MLE).
#include <iostream>
#include <vector>
int main() {
    int n;
    std::cin >> n;
    std::vector<long long> v(200000000);
    for (size_t i = 0; i < v.size(); ++i) v[i] = (long long)i * n; // ghi để bộ nhớ thực sự được dùng
    long long s = 0;
    for (size_t i = 0; i < v.size(); i += 4096) s += v[i];
    std::cout << s << '\n';
    return 0;
}
