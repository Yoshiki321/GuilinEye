using System.Collections.Generic;

namespace GuilinEye.Core
{
    /// <summary>
    /// 测试用动作探针：记录每个模块被“真正接受”的业务动作（过了去抖与冷却）。
    /// 只读计数，不改变任何逻辑；正式版无副作用。
    /// </summary>
    public static class ModuleProbe
    {
        static readonly Dictionary<string, Dictionary<string, int>> Map =
            new Dictionary<string, Dictionary<string, int>>();

        public static void Reset(string moduleId)
        {
            if (string.IsNullOrEmpty(moduleId)) { Map.Clear(); return; }
            Map.Remove(moduleId);
        }

        public static void ResetAll()
        {
            Map.Clear();
        }

        public static void Record(string moduleId, string action)
        {
            if (string.IsNullOrEmpty(moduleId) || string.IsNullOrEmpty(action)) return;
            Dictionary<string, int> actions;
            if (!Map.TryGetValue(moduleId, out actions))
            {
                actions = new Dictionary<string, int>();
                Map[moduleId] = actions;
            }
            int n;
            actions.TryGetValue(action, out n);
            actions[action] = n + 1;
        }

        public static int Count(string moduleId, string action)
        {
            Dictionary<string, int> actions;
            int n;
            if (Map.TryGetValue(moduleId, out actions) && actions.TryGetValue(action, out n)) return n;
            return 0;
        }

        public static int CountPrefix(string moduleId, string prefix)
        {
            Dictionary<string, int> actions;
            if (!Map.TryGetValue(moduleId, out actions)) return 0;
            var total = 0;
            foreach (var kv in actions)
                if (string.IsNullOrEmpty(prefix) || kv.Key.StartsWith(prefix)) total += kv.Value;
            return total;
        }

        public static string Dump(string moduleId)
        {
            Dictionary<string, int> actions;
            if (!Map.TryGetValue(moduleId, out actions)) return "(none)";
            var parts = new List<string>();
            foreach (var kv in actions) parts.Add(kv.Key + "=" + kv.Value);
            return string.Join(", ", parts.ToArray());
        }
    }
}
