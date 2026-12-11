namespace AutoJudge.Core.Models;

/// <summary>Kết quả chấm của một test hoặc một bài.</summary>
public enum Verdict
{
    /// <summary>Chưa chấm.</summary>
    Pending,
    /// <summary>Accepted – đúng.</summary>
    AC,
    /// <summary>Wrong Answer – sai kết quả.</summary>
    WA,
    /// <summary>Partially Correct – đúng một phần (checker trả điểm 0..1).</summary>
    PC,
    /// <summary>Time Limit Exceeded – quá thời gian.</summary>
    TLE,
    /// <summary>Memory Limit Exceeded – quá bộ nhớ.</summary>
    MLE,
    /// <summary>Runtime Error – lỗi khi chạy (exit code khác 0).</summary>
    RE,
    /// <summary>Compilation Error – lỗi biên dịch.</summary>
    CE,
    /// <summary>Output Limit Exceeded – ghi ra quá nhiều dữ liệu.</summary>
    OLE,
    /// <summary>Internal Error – lỗi hệ thống (thiếu compiler, thiếu test...), không phải lỗi thí sinh.</summary>
    IE,
}

/// <summary>Kiểu nhập/xuất của bài.</summary>
public enum IoMode
{
    /// <summary>Đọc stdin, ghi stdout.</summary>
    Stdio,
    /// <summary>Đọc/ghi file (vd SUM.INP / SUM.OUT) trong thư mục làm việc.</summary>
    File,
}

/// <summary>Cách chia điểm cho các test.</summary>
public enum ScoringMode
{
    /// <summary>Chia đều tổng điểm cho các test.</summary>
    Equal,
    /// <summary>Mỗi test có điểm riêng.</summary>
    PerTest,
}

/// <summary>Chế độ so sánh output.</summary>
public enum CheckerKind
{
    /// <summary>(a) Chính xác từng byte.</summary>
    Exact,
    /// <summary>(b) Bỏ khoảng trắng cuối dòng và dòng trống cuối file (mặc định).</summary>
    IgnoreTrailingWhitespace,
    /// <summary>(c) So sánh theo token (tách bằng khoảng trắng).</summary>
    Tokens,
    /// <summary>(d) Số thực với sai số epsilon.</summary>
    Float,
    /// <summary>(e) Checker tùy chỉnh: checker.exe input output answer.</summary>
    Custom,
}
