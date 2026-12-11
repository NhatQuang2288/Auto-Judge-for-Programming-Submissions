// Bài mẫu SUM – vòng lặp vô hạn (TLE).
#include <iostream>
int main() {
    int n;
    std::cin >> n;
    volatile unsigned long long counter = 0; // volatile để compiler không xóa vòng lặp
    while (true) {
        counter = counter + 1;
    }
    std::cout << counter << '\n';
    return 0;
}
