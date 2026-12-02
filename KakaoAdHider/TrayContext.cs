using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using static KakaoAdHider.Native;

namespace KakaoAdHider
{
    /// <summary>
    /// 알림 영역 아이콘과 감시 루프. 카카오톡 프로세스마다 WinEvent 훅을 걸어 창 표시·위치 변경에 즉시 반응하고,
    /// 모든 프로세스의 창 표시 이벤트로 새로 뜬 카카오톡 메인 창을 바로 알아챈다.
    /// 훅이 놓치거나 걸리지 않은 경우를 위해 1초마다 한 번씩 다시 훑고, 실패한 훅은 그때 다시 건다.
    /// </summary>
    internal sealed class TrayContext : ApplicationContext
    {
        const string AppTitle = "카톡 광고 숨김";
        internal const string HookWarning = "실시간 감지 실패 - 1초 간격 확인으로만 동작 중";
        internal const string PersistWarning = "숨김 목록 저장 실패 - 비정상 종료 뒤 광고가 안 돌아올 수 있음";

        readonly NotifyIcon tray;
        readonly ToolStripMenuItem statusItem;
        readonly ToolStripMenuItem hookWarningItem;
        readonly ToolStripMenuItem persistWarningItem;
        readonly ToolStripMenuItem startupItem;
        readonly System.Windows.Forms.Timer scanTimer;
        readonly AdHider hider = new(HiddenWindowStore.DefaultPath);
        readonly Dictionary<uint, IntPtr[]> hooks = new();
        // 네이티브 쪽이 콜백을 계속 쥐고 있으므로 GC되지 않게 필드로 붙잡아 둔다
        readonly WinEventProc winEventProc;
        readonly WinEventProc launchEventProc;
        readonly SynchronizationContext ui;
        IntPtr launchHook;
        HashSet<uint> processIds = new();
        bool applyPending;
        bool scanPending;
        bool exiting;

        public TrayContext(bool silent)
        {
            ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            winEventProc = OnWinEvent;
            launchEventProc = OnAnyWindowShown;

            statusItem = new ToolStripMenuItem { Enabled = false };
            hookWarningItem = new ToolStripMenuItem(HookWarning) { Enabled = false, Visible = false };
            persistWarningItem = new ToolStripMenuItem(PersistWarning) { Enabled = false, Visible = false };
            startupItem = new ToolStripMenuItem(StartupText(StartupState.Off), null, (_, _) => ToggleStartup());
            ShowStartupState(Startup.GetState());
            var menu = new ContextMenuStrip { ShowItemToolTips = true };
            menu.Items.AddRange(new ToolStripItem[]
            {
                statusItem,
                hookWarningItem,
                persistWarningItem,
                new ToolStripSeparator(),
                startupItem,
                new ToolStripMenuItem("창 구조 진단 정보 복사", null, (_, _) => CopyDiagnostics()),
                new ToolStripMenuItem("종료", null, (_, _) => ExitThread())
            });

            tray = new NotifyIcon
            {
                Icon = TrayIcon.Create(),
                ContextMenuStrip = menu,
                Text = AppTitle,
                Visible = true
            };

            // 지난 실행이 [종료] 없이 끝났다면 그때 숨긴 광고 창을 이어받아, 이번 종료 때 함께 되돌린다.
            processIds = AdHider.FindProcessIds();
            hider.AdoptLeftovers(processIds);

            scanTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            scanTimer.Tick += (_, _) => Scan();
            scanTimer.Start();
            Scan();

            if (!silent)
                tray.ShowBalloonTip(4000, AppTitle, "알림 영역에서 실행 중입니다. 끄려면 아이콘을 우클릭해 [종료]를 누르세요.", ToolTipIcon.Info);
        }

        void Scan()
        {
            if (exiting) return;
            processIds = AdHider.FindProcessIds();
            // 사라진 프로세스의 훅과, 걸리지 않은 훅이 있는 프로세스는 풀어 둔다. 후자는 바로 아래에서 다시 건다.
            foreach (var pid in hooks.Where(p => !processIds.Contains(p.Key) || p.Value.Contains(IntPtr.Zero)).Select(p => p.Key).ToList())
                Unhook(pid);
            foreach (var pid in processIds.Where(p => !hooks.ContainsKey(p)))
                hooks[pid] = new[] { Hook(EVENT_OBJECT_SHOW, pid), Hook(EVENT_OBJECT_LOCATIONCHANGE, pid) };
            if (launchHook == IntPtr.Zero)
                launchHook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, launchEventProc, 0, 0,
                    WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            hookWarningItem.Visible = launchHook == IntPtr.Zero || hooks.Values.Any(h => h.Contains(IntPtr.Zero));

            hider.Prune();
            ApplyAll();
        }

        IntPtr Hook(uint eventType, uint pid) =>
            SetWinEventHook(eventType, eventType, IntPtr.Zero, winEventProc, pid, 0, WINEVENT_OUTOFCONTEXT);

        void Unhook(uint pid)
        {
            foreach (var hook in hooks[pid].Where(h => h != IntPtr.Zero))
                UnhookWinEvent(hook);
            hooks.Remove(pid);
        }

        void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != OBJID_WINDOW || idChild != CHILDID_SELF || applyPending || exiting) return;
            // 재배치 한 번에 자식 창 수십 개의 이벤트가 몰려오므로 한 번의 적용으로 묶는다.
            applyPending = true;
            ui.Post(_ => ApplyAll(), null);
        }

        /// <summary>
        /// 모든 프로세스의 창 표시 이벤트. 아직 모르는 프로세스의 카카오톡 메인 창 클래스가 뜨면 1초 주기를 기다리지 않고 바로 훑는다.
        /// 이미 아는 프로세스의 이벤트는 프로세스별 훅이 처리한다.
        /// </summary>
        void OnAnyWindowShown(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != OBJID_WINDOW || idChild != CHILDID_SELF || scanPending || exiting) return;
            var pid = ProcessIdOf(hwnd);
            if (pid == 0 || processIds.Contains(pid) || !AdHider.IsMainWindowClass(ClassName(hwnd))) return;
            scanPending = true;
            ui.Post(_ =>
            {
                scanPending = false;
                Scan();
            }, null);
        }

        void ApplyAll()
        {
            applyPending = false;
            if (exiting) return;
            var mains = AdHider.FindMainWindows(processIds);
            var hiding = mains.Count(hider.Apply) > 0;
            SetStatus(StatusText(mains.Count, hiding));
            persistWarningItem.Visible = hider.PersistError != null;
            persistWarningItem.ToolTipText = hider.PersistError;
        }

        internal static string StatusText(int mainWindows, bool hiding) =>
            mainWindows == 0 ? "카카오톡 실행 대기 중"
            : hiding ? "광고 숨기는 중"
            : "카카오톡 감지됨 (광고 영역 없음)";

        internal static string StartupText(StartupState state) =>
            state == StartupState.OtherPath ? "Windows 시작 시 자동 실행 (옛 위치로 등록됨 - 눌러서 고치기)" : "Windows 시작 시 자동 실행";

        void SetStatus(string status)
        {
            if (statusItem.Text == status) return;
            statusItem.Text = status;
            tray.Text = $"{AppTitle} - {status}";
        }

        void ShowStartupState(StartupState state)
        {
            startupItem.Checked = state == StartupState.On;
            startupItem.Text = StartupText(state);
            startupItem.ToolTipText = state == StartupState.OtherPath
                ? "자동 실행에 다른 위치의 exe가 등록돼 있어 로그인해도 이 exe는 실행되지 않습니다. 누르면 지금 위치로 다시 등록합니다."
                : null;
        }

        void ToggleStartup()
        {
            try
            {
                Startup.SetEnabled(Startup.ShouldEnableOnToggle(Startup.GetState()));
                ShowStartupState(Startup.GetState());
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is System.IO.IOException)
            {
                MessageBox.Show($"자동 실행 설정을 바꾸지 못했습니다.\n{ex.Message}", AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void CopyDiagnostics()
        {
            var ids = AdHider.FindProcessIds();
            var text = Diagnostics.Collect(ids, AdHider.FindMainWindows(ids));
            try
            {
                Clipboard.SetText(text);
                tray.ShowBalloonTip(4000, AppTitle, "창 구조 진단 정보를 클립보드에 복사했습니다. 이슈 제보에 붙여 넣어 주세요.", ToolTipIcon.Info);
            }
            catch (ExternalException ex)
            {
                MessageBox.Show($"클립보드에 복사하지 못했습니다. 잠시 뒤 다시 시도해 주세요.\n{ex.Message}", AppTitle,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override void ExitThreadCore()
        {
            exiting = true;
            scanTimer.Stop();
            foreach (var pid in hooks.Keys.ToList()) Unhook(pid);
            if (launchHook != IntPtr.Zero) UnhookWinEvent(launchHook);
            launchHook = IntPtr.Zero;
            hider.RestoreAll();
            tray.Visible = false;
            tray.Icon.Dispose();
            tray.Dispose();
            base.ExitThreadCore();
        }
    }
}
