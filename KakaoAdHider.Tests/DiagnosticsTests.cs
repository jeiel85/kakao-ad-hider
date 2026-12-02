using KakaoAdHider;
using Xunit;
using static KakaoAdHider.Native;

public sealed class DiagnosticsTests
{
    [Theory]
    [InlineData("", "\"\"")]
    [InlineData(null, "\"\"")]
    [InlineData("OnlineMainView_0x0000000000A1B2C3", "\"OnlineMainView_0x0000000000A1B2C3\"")]
    [InlineData("카카오톡", "(제목 4자 생략)")]
    [InlineData("LockModeView_0x1f2E", "\"LockModeView_0x1f2E\"")]
    [InlineData("John Smith", "(제목 10자 생략)")]
    // 영문만 쓴 대화방·연락처 이름도 내부 이름으로 보지 않는다
    [InlineData("Alice", "(제목 5자 생략)")]
    [InlineData("project-team", "(제목 12자 생략)")]
    [InlineData("dev_team_2026", "(제목 13자 생략)")]
    [InlineData("OnlineMainView", "(제목 14자 생략)")]
    [InlineData("Review_0xZZ", "(제목 11자 생략)")]
    public void MaskTitleKeepsOnlyInternalNames(string title, string expected) => Assert.Equal(expected, Diagnostics.MaskTitle(title));

    [Fact]
    public void FormatListsWindowsWithIndentAndNotes()
    {
        var text = Diagnostics.Format("header", new[]
        {
            new Diagnostics.WindowInfo(0, 0x10, 0, "EVA_Window_Dblclk", "카카오톡", new RECT { Left = 1, Top = 2, Right = 401, Bottom = 702 }, true, "메인 창"),
            new Diagnostics.WindowInfo(1, 0x20, 0x10, "EVA_ChildWindow", "", new RECT { Left = 1, Top = 600, Right = 401, Bottom = 702 }, false, null),
        });

        Assert.Equal(
            "header\n" +
            "0x10 EVA_Window_Dblclk (제목 4자 생략) [1,2 400x700] 보임 ← 메인 창\n" +
            "  0x20 EVA_ChildWindow \"\" [1,600 400x102] 숨김 owner=0x10\n",
            text);
    }

    [Fact]
    public void WarningsAndStatusTexts()
    {
        Assert.Equal("카카오톡 실행 대기 중", TrayContext.StatusText(0, false));
        Assert.Equal("광고 숨기는 중", TrayContext.StatusText(1, true));
        Assert.Equal("카카오톡 감지됨 (광고 영역 없음)", TrayContext.StatusText(1, false));
        // NotifyIcon.Text는 63자를 넘으면 예외를 던지므로 가장 긴 상태도 그 안에 들어가야 한다.
        Assert.True(("카톡 광고 숨김 - " + TrayContext.StatusText(1, false)).Length <= 63);
    }
}
