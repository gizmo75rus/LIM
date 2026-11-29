namespace LIM.UnitTests.Connector.TestDoubles;

internal static class MessageFixtures
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name))
        .Replace("\r\n", "\n").Replace('\n', '\r').TrimEnd('\r') + "\r";
}
