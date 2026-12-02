using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using static KakaoAdHider.Native;

namespace KakaoAdHider
{
    /// <summary>
    /// 카카오톡 업데이트로 창 구조가 바뀌어 광고 영역을 못 찾을 때 제보에 붙일 창 계층 요약을 만든다.
    /// 창을 읽기만 하고 아무것도 바꾸지 않는다.
    /// </summary>
    /// <remarks>
    /// 채팅방 창 제목에는 대화 상대·방 이름이 들어가므로, 카카오톡 내부 뷰 이름 형식(OnlineMainView_0x… 등)에 맞는 제목만 그대로 싣고
    /// 나머지 제목은 글자 수만 남긴다.
    /// </remarks>
    internal static class Diagnostics
    {
        // 카카오톡 내부 뷰 이름 형식(OnlineMainView_0x0000000000A1B2C3, LockModeView_0x… 등).
        // 영문만 쓴 대화방·연락처 이름(Alice, project-team)이 걸리지 않도록 글자 종류가 아니라 이 형식만 허용한다.
        static readonly Regex InternalName = new(@"^[A-Za-z][A-Za-z0-9]*View_0x[0-9A-Fa-f]+$");

        internal readonly struct WindowInfo
        {
            public readonly int Depth;
            public readonly long Handle;
            public readonly long Owner;
            public readonly string ClassName;
            public readonly string Title;
            public readonly RECT Rect;
            public readonly bool Visible;
            public readonly string Note;

            public WindowInfo(int depth, long handle, long owner, string className, string title, RECT rect, bool visible, string note)
            {
                Depth = depth;
                Handle = handle;
                Owner = owner;
                ClassName = className;
                Title = title;
                Rect = rect;
                Visible = visible;
                Note = note;
            }
        }

        public static string MaskTitle(string title)
        {
            if (string.IsNullOrEmpty(title)) return "\"\"";
            return InternalName.IsMatch(title) ? $"\"{title}\"" : $"(제목 {title.Length}자 생략)";
        }

        public static string Format(string header, IEnumerable<WindowInfo> windows)
        {
            var sb = new StringBuilder(header).Append('\n');
            foreach (var w in windows)
            {
                sb.Append(new string(' ', w.Depth * 2))
                  .Append("0x").Append(w.Handle.ToString("X", CultureInfo.InvariantCulture))
                  .Append(' ').Append(w.ClassName)
                  .Append(' ').Append(MaskTitle(w.Title))
                  .Append(string.Format(CultureInfo.InvariantCulture, " [{0},{1} {2}x{3}]", w.Rect.Left, w.Rect.Top, w.Rect.Width, w.Rect.Height))
                  .Append(w.Visible ? " 보임" : " 숨김");
                if (w.Owner != 0) sb.Append(" owner=0x").Append(w.Owner.ToString("X", CultureInfo.InvariantCulture));
                if (!string.IsNullOrEmpty(w.Note)) sb.Append(" ← ").Append(w.Note);
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>카카오톡 프로세스의 최상위 창(보이는 창과 메인 창 클래스의 창)과 그 직계 자식 창을 모은다.</summary>
        public static string Collect(HashSet<uint> processIds, IEnumerable<IntPtr> recognizedMains)
        {
            var mains = new HashSet<IntPtr>(recognizedMains);
            var windows = new List<WindowInfo>();
            EnumWindows((h, _) =>
            {
                if (!processIds.Contains(ProcessIdOf(h))) return true;
                var visible = HasVisibleStyle(h);
                var className = ClassName(h);
                if (!visible && !AdHider.IsMainWindowClass(className)) return true;

                string note = null;
                if (mains.Contains(h)) note = AdHider.HasAdLayout(h) ? "메인 창, 광고 슬롯 인식" : "메인 창, 광고 슬롯 못 찾음";
                windows.Add(Describe(0, h, className, note));
                if (visible)
                    foreach (var child in Children(h))
                        windows.Add(Describe(1, child, ClassName(child), null));
                return true;
            }, IntPtr.Zero);

            var header = string.Format(CultureInfo.InvariantCulture,
                "카톡 광고 숨김 {0} 창 구조 진단 · Windows {1} · 카카오톡 프로세스 {2}개 · 인식한 메인 창 {3}개",
                typeof(Diagnostics).Assembly.GetName().Version, Environment.OSVersion.Version, processIds.Count, mains.Count);
            return Format(header, windows);
        }

        static WindowInfo Describe(int depth, IntPtr h, string className, string note)
        {
            GetWindowRect(h, out var rect);
            return new WindowInfo(depth, h.ToInt64(), GetWindow(h, GW_OWNER).ToInt64(), className, Text(h), rect, HasVisibleStyle(h), note);
        }
    }
}
