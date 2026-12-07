using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace KissDesktop
{
    public sealed class DictResult
    {
        public string Word { get; set; }
        public string UkPhone { get; set; }
        public string UsPhone { get; set; }
        public List<string> Explains { get; set; }

        public DictResult()
        {
            Word = "";
            UkPhone = "";
            UsPhone = "";
            Explains = new List<string>();
        }

        public string PhoneticLine
        {
            get
            {
                List<string> parts = new List<string>();
                if (!string.IsNullOrEmpty(UkPhone)) parts.Add("英 /" + UkPhone + "/");
                if (!string.IsNullOrEmpty(UsPhone)) parts.Add("美 /" + UsPhone + "/");
                return string.Join("    ", parts.ToArray());
            }
        }
    }

    /// <summary>
    /// 单词音标/释义：有道公开词典接口。只在「看起来是一个英文词/短语」时查，
    /// 失败静默返回 null，不影响主翻译。
    /// </summary>
    internal static class DictionaryLookup
    {
        private static readonly JavaScriptSerializer Ser = new JavaScriptSerializer();
        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            return NetFactory.Create(8);
        }

        public static bool IsLookupable(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.Trim();
            if (t.Length == 0 || t.Length > 40) return false;
            if (!Regex.IsMatch(t, "^[A-Za-z][A-Za-z'’\\- ]*$")) return false;
            string[] words = t.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return words.Length >= 1 && words.Length <= 3;
        }

        public static async Task<DictResult> LookupAsync(string word, CancellationToken ct)
        {
            try
            {
                string url = "https://dict.youdao.com/jsonapi?q=" + Uri.EscapeDataString(word.Trim());
                string json;
                using (HttpResponseMessage response = await Http.GetAsync(url, ct).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode) return null;
                    json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                }

                Dictionary<string, object> root = Ser.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return null;
                Dictionary<string, object> ec = GetDict(root, "ec");
                if (ec == null) return null;
                object[] words = GetArray(ec, "word");
                if (words == null || words.Length == 0) return null;
                Dictionary<string, object> entry = words[0] as Dictionary<string, object>;
                if (entry == null) return null;

                DictResult result = new DictResult();
                result.Word = word.Trim();
                result.UkPhone = GetString(entry, "ukphone");
                result.UsPhone = GetString(entry, "usphone");

                object[] trs = GetArray(entry, "trs");
                if (trs != null)
                {
                    for (int i = 0; i < trs.Length && result.Explains.Count < 3; i++)
                    {
                        Dictionary<string, object> trsItem = trs[i] as Dictionary<string, object>;
                        if (trsItem == null) continue;
                        object[] tr = GetArray(trsItem, "tr");
                        if (tr == null || tr.Length == 0) continue;
                        Dictionary<string, object> trItem = tr[0] as Dictionary<string, object>;
                        if (trItem == null) continue;
                        Dictionary<string, object> l = GetDict(trItem, "l");
                        if (l == null) continue;

                        object value;
                        if (!l.TryGetValue("i", out value) || value == null) continue;
                        object[] list = value as object[];
                        if (list != null)
                        {
                            for (int j = 0; j < list.Length; j++)
                            {
                                string s = list[j] == null ? "" : list[j].ToString().Trim();
                                if (s.Length > 0 && result.Explains.Count < 3) result.Explains.Add(s);
                            }
                        }
                        else
                        {
                            string s = value.ToString().Trim();
                            if (s.Length > 0) result.Explains.Add(s);
                        }
                    }
                }

                if (string.IsNullOrEmpty(result.UkPhone)
                    && string.IsNullOrEmpty(result.UsPhone)
                    && result.Explains.Count == 0)
                    return null;
                return result;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch
            {
                return null;
            }
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> parent, string key)
        {
            if (parent == null) return null;
            object value;
            if (!parent.TryGetValue(key, out value)) return null;
            return value as Dictionary<string, object>;
        }

        private static object[] GetArray(Dictionary<string, object> parent, string key)
        {
            if (parent == null) return null;
            object value;
            if (!parent.TryGetValue(key, out value)) return null;
            return value as object[];
        }

        private static string GetString(Dictionary<string, object> parent, string key)
        {
            if (parent == null) return "";
            object value;
            if (!parent.TryGetValue(key, out value) || value == null) return "";
            return value.ToString().Trim();
        }
    }
}
