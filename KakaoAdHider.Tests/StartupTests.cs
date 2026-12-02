using KakaoAdHider;
using Xunit;

public sealed class StartupTests
{
    const string Expected = "\"C:\\Apps\\KakaoAdHider.exe\" --startup";

    [Fact]
    public void MissingValueIsOff() => Assert.Equal(StartupState.Off, Startup.Evaluate(null, Expected));

    [Fact]
    public void BlankValueIsOff() => Assert.Equal(StartupState.Off, Startup.Evaluate("  ", Expected));

    [Fact]
    public void SameCommandIgnoringCaseIsOn() =>
        Assert.Equal(StartupState.On, Startup.Evaluate("\"c:\\apps\\kakaoadhider.exe\" --startup", Expected));

    [Fact]
    public void OldPathIsOtherPath() =>
        Assert.Equal(StartupState.OtherPath, Startup.Evaluate("\"C:\\Users\\me\\Downloads\\KakaoAdHider.exe\" --startup", Expected));

    [Fact]
    public void NonStringValueIsOtherPath() => Assert.Equal(StartupState.OtherPath, Startup.Evaluate(new byte[] { 1 }, Expected));

    [Theory]
    [InlineData((int)StartupState.Off, true)]
    [InlineData((int)StartupState.On, false)]
    [InlineData((int)StartupState.OtherPath, true)] // 옛 경로를 지우는 대신 지금 경로로 고쳐 등록한다
    public void ToggleTarget(int state, bool enable) => Assert.Equal(enable, Startup.ShouldEnableOnToggle((StartupState)state));

    [Fact]
    public void MenuTextMentionsOldPathOnlyWhenMismatched()
    {
        Assert.Equal("Windows 시작 시 자동 실행", TrayContext.StartupText(StartupState.On));
        Assert.Equal("Windows 시작 시 자동 실행", TrayContext.StartupText(StartupState.Off));
        Assert.Contains("옛 위치", TrayContext.StartupText(StartupState.OtherPath));
    }
}
