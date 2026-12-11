# Bài mẫu SUM – lời giải đúng bằng Python (AC).
import sys


def main():
    data = sys.stdin.buffer.read().split()
    n = int(data[0])
    print(sum(int(x) for x in data[1:n + 1]))


main()
