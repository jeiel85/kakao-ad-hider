using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace KakaoAdHider
{
    /// <summary>이 앱이 숨긴 창 하나. 핸들 값이 다른 창에 재사용됐는지 가리기 위해 프로세스 ID와 클래스 이름을 함께 둔다.</summary>
    internal readonly struct HiddenWindowRecord
    {
        public readonly long Handle;
        public readonly uint ProcessId;
        public readonly string ClassName;

        public HiddenWindowRecord(long handle, uint processId, string className)
        {
            Handle = handle;
            ProcessId = processId;
            ClassName = className;
        }
    }

    /// <summary>
    /// 숨긴 창 목록을 파일에 적어 둔다. 작업 관리자 종료·충돌처럼 [종료] 메뉴를 거치지 않고 끝나면
    /// 숨긴 광고 창이 그대로 남으므로, 다음 실행이 이 목록을 읽어 그 창들을 이어받고 종료할 때 되돌린다.
    /// </summary>
    /// <remarks>형식: 한 줄에 한 창, <c>핸들\t프로세스ID\t클래스이름</c>(UTF-8). 숨긴 창이 없으면 파일을 지운다.</remarks>
    internal static class HiddenWindowStore
    {
        public static string DefaultPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KakaoAdHider", "hidden-windows.txt");

        public static string Serialize(IEnumerable<HiddenWindowRecord> records)
        {
            var sb = new StringBuilder();
            foreach (var r in records)
                sb.Append(r.Handle.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(r.ProcessId.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(r.ClassName).Append('\n');
            return sb.ToString();
        }

        /// <summary>형식에 맞지 않는 줄은 건너뛴다(손상된 파일 때문에 시작이 실패하지 않게).</summary>
        public static List<HiddenWindowRecord> Parse(string text)
        {
            var records = new List<HiddenWindowRecord>();
            foreach (var raw in (text ?? "").Split('\n'))
            {
                var parts = raw.TrimEnd('\r').Split('\t');
                if (parts.Length == 3
                    && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var handle) && handle != 0
                    && uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) && pid != 0
                    && parts[2].Length > 0)
                    records.Add(new HiddenWindowRecord(handle, pid, parts[2]));
            }
            return records;
        }

        public static List<HiddenWindowRecord> Load(string path) =>
            File.Exists(path) ? Parse(File.ReadAllText(path, Encoding.UTF8)) : new List<HiddenWindowRecord>();

        /// <summary>임시 파일에 쓴 뒤 바꿔 끼워, 쓰는 도중 끝나도 이전 목록이 깨지지 않게 한다.</summary>
        public static void Save(string path, IEnumerable<HiddenWindowRecord> records)
        {
            var list = records.ToList();
            if (list.Count == 0)
            {
                if (File.Exists(path)) File.Delete(path);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, Serialize(list), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
    }
}
