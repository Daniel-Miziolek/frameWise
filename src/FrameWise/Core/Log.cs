namespace FrameWise.Core;

public static class Log
{
    private static readonly object Gate = new();
    private static readonly string File = Path.Combine(Paths.Data, "log.txt");
    private static readonly Dictionary<string, DateTime> Recent = [];

    public static void Error(string area, Exception ex) => Write($"{area}: {ex.GetType().Name}: {ex.Message}");

    public static void Write(string message)
    {
        lock (Gate)
        {
            if (Recent.TryGetValue(message, out var last) && DateTime.UtcNow - last < TimeSpan.FromMinutes(5)) return;
            if (Recent.Count > 200) Recent.Clear();
            Recent[message] = DateTime.UtcNow;
            try
            {
                if (System.IO.File.Exists(File) && new FileInfo(File).Length > 1_000_000) System.IO.File.Delete(File);
                System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
            catch (IOException) { }
        }
    }
}
