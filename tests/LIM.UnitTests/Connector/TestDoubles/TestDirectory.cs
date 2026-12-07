namespace LIM.UnitTests.Connector.TestDoubles;

internal sealed class TestDirectory : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "lim-tests-" + Guid.NewGuid().ToString("N"));
    public TestDirectory() => Directory.CreateDirectory(_path);
    public string File(string name) => Path.Combine(_path, name);
    public void Dispose()
    {
        var target = Path.GetFullPath(_path);
        if (!target.StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(target).StartsWith("lim-tests-", StringComparison.Ordinal))
            throw new InvalidOperationException("Invalid test directory.");
        if (Directory.Exists(target)) Directory.Delete(target, true);
    }
}
