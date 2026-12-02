using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KakaoAdHider
{
    internal enum StartupState
    {
        /// <summary>등록돼 있지 않다.</summary>
        Off,
        /// <summary>지금 실행 중인 exe 경로로 등록돼 있다.</summary>
        On,
        /// <summary>다른 값(대개 exe를 옮기기 전의 옛 경로)으로 등록돼 있다. 로그인해도 이 exe는 실행되지 않는다.</summary>
        OtherPath
    }

    /// <summary>현재 사용자 Run 키로 로그인 시 자동 실행을 켜고 끈다(관리자 권한 불필요).</summary>
    internal static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "KakaoAdHider";
        public const string SilentArg = "--startup";

        static string Command => $"\"{Application.ExecutablePath}\" {SilentArg}";

        public static StartupState GetState()
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return Evaluate(key?.GetValue(ValueName), Command);
        }

        public static StartupState Evaluate(object registered, string expected)
        {
            if (registered == null || registered is string s && s.Trim().Length == 0) return StartupState.Off;
            return registered is string value && string.Equals(value, expected, StringComparison.OrdinalIgnoreCase)
                ? StartupState.On
                : StartupState.OtherPath;
        }

        /// <summary>메뉴를 눌렀을 때 켤지 여부. 다른 경로로 등록돼 있으면 끄지 않고 지금 경로로 고쳐 등록한다.</summary>
        public static bool ShouldEnableOnToggle(StartupState state) => state != StartupState.On;

        public static void SetEnabled(bool enabled)
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(ValueName, Command);
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
