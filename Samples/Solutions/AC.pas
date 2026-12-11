{ Bài mẫu SUM – lời giải đúng bằng Pascal (AC). }
program SUM;
var
  n, i: longint;
  x, s: int64;
begin
  read(n);
  s := 0;
  for i := 1 to n do
  begin
    read(x);
    s := s + x;
  end;
  writeln(s);
end.
