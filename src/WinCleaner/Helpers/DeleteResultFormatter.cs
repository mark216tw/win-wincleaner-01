using Com.WinCleaner.Models;

namespace Com.WinCleaner.Helpers;

public static class DeleteResultFormatter
{
    public static string DescribeSize(DeleteResult result)
    {
        var freed = $"釋放 {ByteSizeFormatter.Format(result.FreedBytes)}";
        if (result.MovedBytes == 0)
        {
            return freed;
        }

        var moved = $"移出 {ByteSizeFormatter.Format(result.MovedBytes)}（清空資源回收筒／隔離區後才會釋放）";
        return result.FreedBytes == 0 ? moved : $"{freed}，另{moved}";
    }
}
