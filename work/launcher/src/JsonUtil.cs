using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace BattleriteArenaLauncher
{
    public static class JsonUtil
    {
        static JavaScriptSerializer CreateSerializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
        }

        public static string Serialize(object obj)
        {
            return CreateSerializer().Serialize(obj);
        }

        public static T Deserialize<T>(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return default(T);
            return CreateSerializer().Deserialize<T>(json);
        }

        public static Dictionary<string, object> DeserializeDict(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, object>();
            return CreateSerializer().Deserialize<Dictionary<string, object>>(json) ?? new Dictionary<string, object>();
        }

        public static string GetString(Dictionary<string, object> dict, string key, string fallback = "")
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
                return Convert.ToString(val);
            return fallback;
        }

        public static int GetInt(Dictionary<string, object> dict, string key, int fallback = 0)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                int parsed;
                if (int.TryParse(Convert.ToString(val), out parsed)) return parsed;
            }
            return fallback;
        }

        public static bool GetBool(Dictionary<string, object> dict, string key, bool fallback = false)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                if (val is bool) return (bool)val;
                bool parsed;
                if (bool.TryParse(Convert.ToString(val), out parsed)) return parsed;
            }
            return fallback;
        }

        public static List<string> GetStringList(Dictionary<string, object> dict, string key)
        {
            var result = new List<string>();
            object val;
            if (dict == null || !dict.TryGetValue(key, out val) || val == null) return result;
            var enumerable = val as System.Collections.IEnumerable;
            if (enumerable == null || val is string) return result;
            foreach (var item in enumerable)
            {
                if (item != null) result.Add(Convert.ToString(item));
            }
            return result;
        }

        public static string Sha256File(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToUpperInvariant();
            }
        }

        public static string Sha256Bytes(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToUpperInvariant();
            }
        }

        public static string Sha256Text(string text)
        {
            return Sha256Bytes(Encoding.UTF8.GetBytes(text ?? ""));
        }

        public static void WriteJsonFile(string path, object obj)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, Serialize(obj), new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, null); }
                catch { File.Copy(tmp, path, true); File.Delete(tmp); }
            }
            else
            {
                File.Move(tmp, path);
            }
        }

        public static T ReadJsonFile<T>(string path, Func<T> fallbackFactory)
        {
            try
            {
                if (!File.Exists(path)) return fallbackFactory();
                var text = File.ReadAllText(path, Encoding.UTF8);
                var val = Deserialize<T>(text);
                return val != null ? val : fallbackFactory();
            }
            catch
            {
                return fallbackFactory();
            }
        }
    }
}
