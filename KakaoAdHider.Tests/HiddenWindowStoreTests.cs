using System;
using System.IO;
using System.Linq;
using KakaoAdHider;
using Xunit;

public sealed class HiddenWindowStoreTests : IDisposable
{
    readonly string directory = Path.Combine(Path.GetTempPath(), "KakaoAdHider.Tests", Guid.NewGuid().ToString("N"));
    string StatePath => Path.Combine(directory, "hidden-windows.txt");

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public void SerializeAndParseRoundTrip()
    {
        var records = new[]
        {
            new HiddenWindowRecord(0x1234, 42, "EVA_ChildWindow"),
            new HiddenWindowRecord(long.MaxValue, uint.MaxValue, "EVA_Window_Dblclk"),
        };

        var parsed = HiddenWindowStore.Parse(HiddenWindowStore.Serialize(records));

        Assert.Equal(records.Select(r => (r.Handle, r.ProcessId, r.ClassName)), parsed.Select(r => (r.Handle, r.ProcessId, r.ClassName)));
    }

    [Fact]
    public void ParseSkipsMalformedLines()
    {
        var text = "garbage\r\n0\t42\tEVA_ChildWindow\n100\t0\tEVA_ChildWindow\n100\t42\t\n100\t42\tA\tB\nx\t42\tEVA\n200\t7\tEVA_ChildWindow\r\n";

        var parsed = HiddenWindowStore.Parse(text);

        var only = Assert.Single(parsed);
        Assert.Equal(200, only.Handle);
        Assert.Equal(7u, only.ProcessId);
        Assert.Equal("EVA_ChildWindow", only.ClassName);
    }

    [Fact]
    public void ParseNullIsEmpty() => Assert.Empty(HiddenWindowStore.Parse(null));

    [Fact]
    public void SaveThenLoadAndOverwrite()
    {
        HiddenWindowStore.Save(StatePath, new[] { new HiddenWindowRecord(1, 2, "A") });
        HiddenWindowStore.Save(StatePath, new[] { new HiddenWindowRecord(3, 4, "B"), new HiddenWindowRecord(5, 6, "C") });

        var loaded = HiddenWindowStore.Load(StatePath);

        Assert.Equal(new[] { 3L, 5L }, loaded.Select(r => r.Handle));
        Assert.False(File.Exists(StatePath + ".tmp"));
    }

    [Fact]
    public void SavingEmptyListDeletesFile()
    {
        HiddenWindowStore.Save(StatePath, new[] { new HiddenWindowRecord(1, 2, "A") });
        HiddenWindowStore.Save(StatePath, Array.Empty<HiddenWindowRecord>());

        Assert.False(File.Exists(StatePath));
        Assert.Empty(HiddenWindowStore.Load(StatePath));
    }

    [Fact]
    public void LoadMissingFileIsEmpty() => Assert.Empty(HiddenWindowStore.Load(StatePath));
}
