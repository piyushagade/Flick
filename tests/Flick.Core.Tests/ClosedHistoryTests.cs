using Flick.Core.History;
using Xunit;

namespace Flick.Core.Tests;

public class ClosedHistoryTests
{
    [Fact]
    public void PushAndPop_SmartAndTypedFilters_RespectLifoOrder()
    {
        var store = new ClosedHistoryStore(maxItems: 10);

        store.PushFolder(@"C:\Users\Test\Documents");
        store.PushApp(@"C:\Windows\notepad.exe", "Notepad", "notes.txt - Notepad", @"C:\notes.txt");
        store.PushFolder(@"C:\Users\Test\Downloads");

        Assert.Equal(3, store.GetRecent().Count);

        // Smart pop returns most recently closed overall (Downloads folder)
        var latest = store.PopLatest();
        Assert.NotNull(latest);
        Assert.Equal(ClosedEntryKind.Folder, latest!.Kind);
        Assert.Equal("Downloads", latest.DisplayName);

        // Typed pop for Folder skips Notepad and returns Documents
        var folder = store.PopLatest(ClosedEntryKind.Folder);
        Assert.NotNull(folder);
        Assert.Equal(@"C:\Users\Test\Documents", folder!.TargetPath);

        // Remaining item is Notepad
        var app = store.PopLatest(ClosedEntryKind.App);
        Assert.NotNull(app);
        Assert.Equal("Notepad", app!.DisplayName);
        Assert.Equal(@"C:\notes.txt", app.Arguments);
        Assert.Empty(store.GetRecent());
    }

    [Fact]
    public void Push_DeduplicatesCaseInsensitivelyAndEnforcesCapacity()
    {
        var store = new ClosedHistoryStore(maxItems: 2);

        store.PushFolder(@"C:\Alpha");
        store.PushFolder(@"C:\Beta");
        store.PushFolder(@"c:\alpha"); // Moves Alpha to top without duplicating

        var recent = store.GetRecent();
        Assert.Equal(2, recent.Count);
        Assert.Equal(@"c:\alpha", recent[0].TargetPath);
        Assert.Equal(@"C:\Beta", recent[1].TargetPath);

        store.PushFolder(@"C:\Gamma");
        recent = store.GetRecent();
        Assert.Equal(2, recent.Count);
        Assert.Equal(@"C:\Gamma", recent[0].TargetPath);
        Assert.Equal(@"c:\alpha", recent[1].TargetPath);
    }

    [Fact]
    public void PopBatch_ReturnsUpToRequestedCount()
    {
        var store = new ClosedHistoryStore(maxItems: 10);
        store.PushFolder(@"C:\One");
        store.PushApp(@"C:\App1.exe", "App1");
        store.PushFolder(@"C:\Two");
        store.PushApp(@"C:\App2.exe", "App2");

        var batch = store.PopBatch(3);
        Assert.Equal(3, batch.Count);
        Assert.Equal("App2", batch[0].DisplayName);
        Assert.Equal("Two", batch[1].DisplayName);
        Assert.Equal("App1", batch[2].DisplayName);
        Assert.Single(store.GetRecent());
    }

    [Fact]
    public void Persistence_SavesAndReloadsFromDisk()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"flick-history-{Guid.NewGuid():N}.json");
        try
        {
            var writer = new ClosedHistoryStore(maxItems: 5, storagePath: tempPath);
            writer.PushFolder(@"C:\Projects\Flick");
            writer.PushApp(@"C:\Tools\Code.exe", "Code", "Flick - Visual Studio Code", @"--folder-uri C:\Projects\Flick");

            var reader = new ClosedHistoryStore(maxItems: 5, storagePath: tempPath);
            var items = reader.GetRecent();
            Assert.Equal(2, items.Count);
            Assert.Equal("Code", items[0].DisplayName);
            Assert.Equal(@"--folder-uri C:\Projects\Flick", items[0].Arguments);
            Assert.Equal(@"C:\Projects\Flick", items[1].TargetPath);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Theory]
    [InlineData("file:///C:/Program%20Files", @"C:\Program Files")]
    [InlineData("file:///C:/Users/Test/Caf%C3%A9/", @"C:\Users\Test\Café")]
    [InlineData("file://server/share/docs", @"\\server\share\docs")]
    [InlineData("https://example.com", null)]
    [InlineData("about:blank", null)]
    [InlineData("", null)]
    public void DecodeExplorerFileUrl_HandlesLocalUtf8UncAndInvalidUrls(string url, string? expected)
    {
        string? actual = ClosedHistoryStore.DecodeExplorerFileUrl(url);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\Code.exe\" \"C:\\Repo\\Flick\"", "C:\\Program Files\\Code.exe", "\"C:\\Repo\\Flick\"")]
    [InlineData("\"C:\\Windows\\notepad.exe\"", "C:\\Windows\\notepad.exe", null)]
    [InlineData("C:\\Windows\\notepad.exe notes.txt", "C:\\Windows\\notepad.exe", "notes.txt")]
    [InlineData("C:\\Windows\\notepad.exe", "C:\\Windows\\notepad.exe", null)]
    [InlineData(null, "C:\\Windows\\notepad.exe", null)]
    public void ExtractArgumentsFromCommandLine_ParsesCorrectly(string? cmdLine, string exePath, string? expected)
    {
        string? actual = ClosedHistoryStore.ExtractArgumentsFromCommandLine(cmdLine, exePath);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void IsBlacklisted_MatchesBinsByExeNameDisplayNameOrTitle()
    {
        string[] blacklist = ["bins", "bins.exe", "Picture in picture"];

        Assert.True(ClosedHistoryStore.IsBlacklisted(@"C:\Program Files\Bins\Bins.exe", "Bins", "Bin", blacklist));
        Assert.True(ClosedHistoryStore.IsBlacklisted(@"C:\Program Files\Bins\BinsHelper.exe", "BinsHelper", "Bins - Settings", blacklist));
        Assert.True(ClosedHistoryStore.IsBlacklisted(@"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", "msedge", "Picture in picture", blacklist));
        Assert.False(ClosedHistoryStore.IsBlacklisted(@"C:\Windows\notepad.exe", "Notepad", "Untitled - Notepad", blacklist));
    }

    [Fact]
    public void RemoveWhere_PurgesMatchingEntries()
    {
        var store = new ClosedHistoryStore(maxItems: 10);
        store.PushApp(@"C:\Program Files\Bins\Bins.exe", "Bins", "Bin");
        store.PushApp(@"C:\Windows\notepad.exe", "Notepad", "Untitled - Notepad");

        int removed = store.RemoveWhere(e =>
            ClosedHistoryStore.IsBlacklisted(e.TargetPath, e.DisplayName, e.WindowTitle, ["bins"]));

        Assert.Equal(1, removed);
        var remaining = store.GetRecent();
        Assert.Single(remaining);
        Assert.Equal("Notepad", remaining[0].DisplayName);
    }
}
