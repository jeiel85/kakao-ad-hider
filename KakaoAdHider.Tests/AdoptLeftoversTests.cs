using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using KakaoAdHider;
using Xunit;
using static KakaoAdHider.Native;

/// <summary>
/// 비정상 종료 뒤 숨긴 창을 이어받는 조건. 실제 카카오톡 창은 건드리지 않고 테스트 프로세스가 직접 만든 창만 쓴다.
/// (RestoreAll은 실행 중인 카카오톡 창을 찾아 조작하므로 여기서 부르지 않는다.)
/// </summary>
public sealed class AdoptLeftoversTests : IDisposable
{
    const int WS_POPUP = unchecked((int)0x80000000);
    const int WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000;

    readonly string directory = Path.Combine(Path.GetTempPath(), "KakaoAdHider.Tests", Guid.NewGuid().ToString("N"));
    readonly List<NativeWindow> windows = new();
    readonly uint ownPid = (uint)Process.GetCurrentProcess().Id;

    string StatePath => Path.Combine(directory, "hidden-windows.txt");

    public void Dispose()
    {
        foreach (var w in windows) w.DestroyHandle();
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    IntPtr CreateOwnWindow(bool visible)
    {
        var window = new NativeWindow();
        // 화면 밖, 작업 표시줄에 안 뜨고 포커스를 뺏지 않는 창
        window.CreateHandle(new CreateParams
        {
            X = -32000, Y = -32000, Width = 10, Height = 10,
            Style = WS_POPUP | (visible ? WS_VISIBLE : 0),
            ExStyle = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
        });
        windows.Add(window);
        return window.Handle;
    }

    HiddenWindowRecord RecordOf(IntPtr hwnd, string className = null) =>
        new(hwnd.ToInt64(), ProcessIdOf(hwnd), className ?? ClassName(hwnd));

    AdHider HiderWith(params HiddenWindowRecord[] records)
    {
        HiddenWindowStore.Save(StatePath, records);
        return new AdHider(StatePath);
    }

    [Fact]
    public void AdoptsStillHiddenWindowOfWatchedProcess()
    {
        var hwnd = CreateOwnWindow(visible: false);
        var hider = HiderWith(RecordOf(hwnd));

        hider.AdoptLeftovers(new HashSet<uint> { ownPid });

        Assert.Equal(new[] { hwnd }, hider.HiddenHandles);
        Assert.Null(hider.PersistError);
        Assert.Equal(new[] { hwnd.ToInt64() }, HiddenWindowStore.Load(StatePath).Select(r => r.Handle));
    }

    [Fact]
    public void IgnoresWindowOfProcessThatIsNotWatched()
    {
        var hwnd = CreateOwnWindow(visible: false);
        var hider = HiderWith(RecordOf(hwnd));

        hider.AdoptLeftovers(new HashSet<uint> { ownPid + 1 });

        Assert.Empty(hider.HiddenHandles);
        Assert.False(File.Exists(StatePath));
    }

    [Fact]
    public void IgnoresReusedHandleWithDifferentClass()
    {
        var hwnd = CreateOwnWindow(visible: false);
        var hider = HiderWith(RecordOf(hwnd, "EVA_ChildWindow"));

        hider.AdoptLeftovers(new HashSet<uint> { ownPid });

        Assert.Empty(hider.HiddenHandles);
    }

    [Fact]
    public void IgnoresWindowThatIsVisibleAgain()
    {
        var hwnd = CreateOwnWindow(visible: true);
        var hider = HiderWith(RecordOf(hwnd));

        hider.AdoptLeftovers(new HashSet<uint> { ownPid });

        Assert.Empty(hider.HiddenHandles);
    }

    [Fact]
    public void IgnoresDestroyedWindowAndClearsFile()
    {
        var hwnd = CreateOwnWindow(visible: false);
        var record = RecordOf(hwnd);
        windows.Single().DestroyHandle();
        windows.Clear();
        var hider = HiderWith(record);

        hider.AdoptLeftovers(new HashSet<uint> { ownPid });

        Assert.Empty(hider.HiddenHandles);
        Assert.False(File.Exists(StatePath));
    }

    [Fact]
    public void KeepsAdoptedWindowWhenSaveFails()
    {
        var hwnd = CreateOwnWindow(visible: false);
        var hider = HiderWith(RecordOf(hwnd));
        // 목록은 읽히지만 바꿔 쓸 임시 파일 자리가 폴더라 저장이 실패한다.
        Directory.CreateDirectory(StatePath + ".tmp");

        hider.AdoptLeftovers(new HashSet<uint> { ownPid });

        Assert.NotNull(hider.PersistError);
        Assert.Equal(new[] { hwnd }, hider.HiddenHandles);
    }

    [Fact]
    public void RetriesFailedSaveOnNextScan()
    {
        var hwnd = CreateOwnWindow(visible: false);
        var hider = HiderWith(RecordOf(hwnd));
        var blocker = StatePath + ".tmp";
        Directory.CreateDirectory(blocker);
        hider.AdoptLeftovers(new HashSet<uint> { ownPid });
        Assert.NotNull(hider.PersistError);
        File.Delete(StatePath); // 실패한 저장 뒤 파일이 목록과 어긋난 상태

        hider.Prune(); // 아직 막혀 있으면 계속 실패를 알린다
        Assert.NotNull(hider.PersistError);
        Assert.False(File.Exists(StatePath));

        Directory.Delete(blocker);
        hider.Prune(); // 숨긴 창 목록은 그대로지만 밀린 저장을 다시 시도한다

        Assert.Null(hider.PersistError);
        Assert.Equal(new[] { hwnd.ToInt64() }, HiddenWindowStore.Load(StatePath).Select(r => r.Handle));
    }
}
