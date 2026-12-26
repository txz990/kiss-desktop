using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace KissDesktop
{
    public sealed class TranslationResult
    {
        public string Text { get; set; }
        public string Error { get; set; }
        public bool Ok
        {
            get { return !string.IsNullOrEmpty(Text); }
        }
    }

    /// <summary>默认按顺序尝试免费接口；显式选择的其它引擎不跨服务回退。</summary>
    internal sealed class Translator
    {
        private static readonly Translator Default = new Translator(NetFactory.Create(15));
        private static readonly string[] FallbackOrder = { "google", "mymemory", "index" };
        private readonly JavaScriptSerializer Ser = new JavaScriptSerializer();
        private readonly HttpClient Http;

        internal Translator(HttpClient http)
        {
            Http = http;
        }

        public static Task<TranslationResult> TranslateAsync(
            string text, AppConfig config, CancellationToken cancellationToken)
        {
            return Default.RunAsync(text, config, cancellationToken);
        }

        internal async Task<TranslationResult> RunAsync(
            string text, AppConfig config, CancellationToken cancellationToken)
        {
            try
            {
                if (string.IsNullOrEmpty(text) || text.Trim().Length == 0)
                    return Error("没有可翻译的文字");

                EngineConfig engine = config.Engine ?? new EngineConfig();
                string target = ResolveTarget(text, config.TargetLang);
                int cap = InputCap(engine.Type);
                bool truncated = text.Length > cap;
                string input = truncated ? text.Substring(0, cap) : text;

                string translated = await TranslateWithFallback(input, target, engine, cancellationToken)
                    .ConfigureAwait(false);
                if (truncated)
                    translated += "\n\n[原文过长，仅翻译前 " + cap + " 字]";

                return new TranslationResult { Text = translated };
            }
            catch (OperationCanceledException)
            {
                return Error("翻译已取消");
            }
            catch (Exception ex)
            {
                Log.Error("翻译失败", ex);
                return Error("翻译失败：" + ex.Message);
            }
        }

        private static TranslationResult Error(string message)
        {
            return new TranslationResult { Error = message };
        }

        private async Task<string> TranslateWithFallback(
            string text, string target, EngineConfig engine, CancellationToken ct)
        {
            // 只有 Google 模式允许跨服务回退。自定义接口的文本和 Key 不发给公共服务。
            string[] providers = engine.Type == "google" ? FallbackOrder : new[] { engine.Type };
            List<string> errors = new List<string>();
            foreach (string provider in providers)
            {
                ct.ThrowIfCancellationRequested();
                using (CancellationTokenSource attempt = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    // 设置页和自检总共只有 20 秒，前两家超时也要给最后一家留出时间。
                    if (providers.Length > 1) attempt.CancelAfter(provider == "index" ? 10000 : 4000);
                    string name = provider;
                    try
                    {
                        string result;
                        switch (provider)
                        {
                            case "google":
                                name = "Google";
                                result = await TranslateGoogle(text, target, attempt.Token).ConfigureAwait(false);
                                break;
                            case "mymemory":
                                name = "MyMemory";
                                result = await TranslateMyMemory(text, target, attempt.Token).ConfigureAwait(false);
                                break;
                            case "index":
                                name = "Index-Translate";
                                result = await TranslateIndex(text, target, attempt.Token).ConfigureAwait(false);
                                break;
                            case "custom":
                                name = "自定义接口";
                                result = await TranslateCustom(text, target, engine, attempt.Token).ConfigureAwait(false);
                                break;
                            default:
                                throw new Exception("未知翻译引擎");
                        }
                        ct.ThrowIfCancellationRequested();
                        result = Clean(result);
                        if (result.Length > 0) return result;
                        errors.Add(name + ": 译文为空");
                    }
                    catch (OperationCanceledException)
                    {
                        ct.ThrowIfCancellationRequested();
                        errors.Add(name + ": 请求超时");
                    }
                    catch (Exception ex)
                    {
                        ct.ThrowIfCancellationRequested();
                        errors.Add(name + ": " + Describe(ex));
                    }
                }
            }
            throw new Exception(string.Join("；", errors));
        }

        // ── Google 免费通道 ───────────────────────────────────────────────
        private async Task<string> TranslateGoogle(
            string text, string target, CancellationToken ct)
        {
            string url = "https://translate.googleapis.com/translate_a/single"
                         + "?client=gtx&sl=auto&dt=t&tl=" + Uri.EscapeDataString(GoogleLang(target))
                         + "&q=" + Uri.EscapeDataString(text);
            string json = await GetStringAsync(url, ct).ConfigureAwait(false);
            object[] root = Ser.DeserializeObject(json) as object[];
            if (root == null || root.Length == 0) throw new Exception("谷歌返回格式异常");
            object[] segments = root[0] as object[];
            if (segments == null) throw new Exception("谷歌返回中没有译文");

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < segments.Length; i++)
            {
                object[] segment = segments[i] as object[];
                if (segment == null || segment.Length == 0 || segment[0] == null) continue;
                sb.Append(segment[0].ToString());
            }
            return sb.ToString();
        }

        // ── MyMemory 免费备用（单次最多 500 字符，自动分段）────────────────
        private async Task<string> TranslateMyMemory(
            string text, string target, CancellationToken ct)
        {
            string source = DetectSource(text);
            if (source == target) return text;

            List<string> chunks = SplitForMyMemory(text, 450);
            StringBuilder output = new StringBuilder();

            for (int i = 0; i < chunks.Count; i++)
            {
                string url = "https://api.mymemory.translated.net/get?q="
                             + Uri.EscapeDataString(chunks[i])
                             + "&langpair=" + Uri.EscapeDataString(source + "|" + target);
                string json = await GetStringAsync(url, ct).ConfigureAwait(false);
                Dictionary<string, object> root =
                    Ser.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) throw new Exception("MyMemory 返回格式异常");

                Dictionary<string, object> data = GetDict(root, "responseData");
                string translated = GetString(data, "translatedText");
                string details = GetString(root, "responseDetails");
                int status = GetInt(root, "responseStatus", 0);

                if (status != 200 || string.IsNullOrEmpty(translated)
                    || translated.StartsWith("QUERY LENGTH LIMIT", StringComparison.OrdinalIgnoreCase)
                    || translated.StartsWith("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase))
                {
                    throw new Exception(string.IsNullOrEmpty(details)
                        ? "MyMemory 返回异常" : details);
                }

                if (i > 0) output.Append('\n');
                output.Append(translated);
            }
            return output.ToString();
        }

        private static List<string> SplitForMyMemory(string text, int max)
        {
            List<string> chunks = new List<string>();
            string remaining = (text ?? "").Trim();
            while (remaining.Length > max)
            {
                int cut = -1;
                int floor = Math.Max(0, max - 160);
                for (int i = max; i > floor; i--)
                {
                    char c = remaining[i - 1];
                    if (c == '.' || c == '!' || c == '?' || c == '\n'
                        || c == '。' || c == '！' || c == '？')
                    {
                        cut = i;
                        break;
                    }
                }
                if (cut <= 0)
                {
                    cut = remaining.LastIndexOf(' ', max - 1);
                    if (cut <= 0) cut = max;
                }
                chunks.Add(remaining.Substring(0, cut).Trim());
                remaining = remaining.Substring(cut).Trim();
            }
            if (remaining.Length > 0) chunks.Add(remaining);
            return chunks;
        }

        // ── 哔哩哔哩 Index-Translate 官方公共接口 ───────────────────────
        private async Task<string> TranslateIndex(string text, string target, CancellationToken ct)
        {
            const string url = "https://index-translate.bilibili.com/v1/chat/completions";
            string prompt = "Translate the following text into " + TargetName(target)
                + ". Output only the translation, without explanations.\n\n" + text;
            var body = new
            {
                model = "Index-Translate-9B",
                messages = new[] { new { role = "user", content = prompt } },
                temperature = 0,
                stream = false,
                chat_template_kwargs = new { enable_thinking = false }
            };
            string json = await PostJsonAsync(url, Ser.Serialize(body), null, ct).ConfigureAwait(false);
            string result = ParseCompletion(json);
            if (result.TrimStart().StartsWith("<think>", StringComparison.Ordinal))
            {
                int end = result.IndexOf("</think>", StringComparison.Ordinal);
                if (end < 0) throw new Exception("接口未返回完整译文");
                result = result.Substring(end + "</think>".Length);
            }
            return result;
        }

        // ── 自定义 OpenAI 兼容接口 ────────────────────────────────────────
        private async Task<string> TranslateCustom(
            string text, string target, EngineConfig engine, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(engine.Url))
                throw new Exception("请先在设置里填写接口地址");
            if (string.IsNullOrEmpty(engine.Model))
                throw new Exception("请先在设置里填写模型名");

            string system = "You are a translation engine. Translate the user's text into "
                            + TargetName(target)
                            + ". Output only the translation. No quotes, no explanations, no markdown.";
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["model"] = engine.Model;
            body["messages"] = new object[]
            {
                new Dictionary<string, object> { { "role", "system" }, { "content", system } },
                new Dictionary<string, object> { { "role", "user" }, { "content", text } }
            };
            body["temperature"] = 0;
            body["stream"] = false;

            string json = await PostJsonAsync(engine.Url, Ser.Serialize(body), engine.Key, ct)
                .ConfigureAwait(false);
            return ParseCompletion(json);
        }

        private string ParseCompletion(string json)
        {
            Dictionary<string, object> root = Ser.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) throw new Exception("接口返回格式异常");

            object errorValue;
            if (root.TryGetValue("error", out errorValue) && errorValue != null)
            {
                Dictionary<string, object> errorObject = errorValue as Dictionary<string, object>;
                if (errorObject != null)
                {
                    string message = GetString(errorObject, "message");
                    if (!string.IsNullOrEmpty(message)) throw new Exception(message);
                }
                throw new Exception(errorValue.ToString());
            }

            object choicesValue;
            if (!root.TryGetValue("choices", out choicesValue)) throw new Exception("接口返回中没有 choices");
            object[] choices = choicesValue as object[];
            if (choices == null || choices.Length == 0) throw new Exception("接口返回中没有 choices");
            Dictionary<string, object> choice = choices[0] as Dictionary<string, object>;
            if (choice == null) throw new Exception("接口返回格式异常");
            object messageValue;
            if (!choice.TryGetValue("message", out messageValue)) throw new Exception("接口返回中没有 message");
            Dictionary<string, object> messageObject = messageValue as Dictionary<string, object>;
            if (messageObject == null) throw new Exception("接口返回格式异常");
            object contentValue;
            if (!messageObject.TryGetValue("content", out contentValue) || contentValue == null)
                throw new Exception("接口返回译文为空");
            string content = contentValue as string;
            if (content == null) throw new Exception("接口返回译文格式异常");
            return content;
        }

        // ── HTTP 小工具 ───────────────────────────────────────────────────
        private async Task<string> GetStringAsync(string url, CancellationToken ct)
        {
            using (HttpResponseMessage response = await Http.GetAsync(url, ct).ConfigureAwait(false))
            {
                string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    throw new Exception("HTTP " + (int)response.StatusCode);
                return body;
            }
        }

        private async Task<string> PostJsonAsync(
            string url, string json, string bearerToken, CancellationToken ct)
        {
            using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, url))
            {
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                if (!string.IsNullOrEmpty(bearerToken))
                    request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearerToken);
                using (HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false))
                {
                    string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                        throw new Exception("HTTP " + (int)response.StatusCode);
                    return body;
                }
            }
        }

        // ── 语言 ──────────────────────────────────────────────────────────
        private static string ResolveTarget(string text, string setting)
        {
            if (!string.IsNullOrEmpty(setting) && setting != "auto") return setting;
            // 日文/韩文 → 中文；含汉字的其它内容 → 英文；其余 → 中文
            if (Regex.IsMatch(text, "[぀-ヿ가-힯]")) return "zh-CN";
            if (Regex.IsMatch(text, "[一-鿿]")) return "en";
            return "zh-CN";
        }

        private static string DetectSource(string text)
        {
            if (Regex.IsMatch(text, "[぀-ヿ]")) return "ja";
            if (Regex.IsMatch(text, "[가-힯]")) return "ko";
            if (Regex.IsMatch(text, "[一-鿿]")) return "zh-CN";
            if (Regex.IsMatch(text, "[Ѐ-ӿ]")) return "ru";
            return "en";
        }

        private static int InputCap(string engineType)
        {
            if (engineType == "google" || engineType == "index") return 1800;
            if (engineType == "mymemory") return 3000;
            return 6000;
        }

        private static string GoogleLang(string target)
        {
            return target;
        }

        private static string TargetName(string target)
        {
            switch (target)
            {
                case "zh-CN": return "Simplified Chinese";
                case "en": return "English";
                case "ja": return "Japanese";
                case "ko": return "Korean";
                case "fr": return "French";
                case "de": return "German";
                case "es": return "Spanish";
                case "ru": return "Russian";
            }
            return "Simplified Chinese";
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> parent, string key)
        {
            if (parent == null) return null;
            object value;
            if (!parent.TryGetValue(key, out value)) return null;
            return value as Dictionary<string, object>;
        }

        private static string GetString(Dictionary<string, object> parent, string key)
        {
            if (parent == null) return "";
            object value;
            if (!parent.TryGetValue(key, out value) || value == null) return "";
            return value.ToString();
        }

        private static int GetInt(Dictionary<string, object> parent, string key, int fallback)
        {
            if (parent == null) return fallback;
            object value;
            if (!parent.TryGetValue(key, out value) || value == null) return fallback;
            try
            {
                if (value is int) return (int)value;
                if (value is long) return (int)(long)value;
                int parsed;
                if (int.TryParse(value.ToString(), out parsed)) return parsed;
            }
            catch
            {
            }
            return fallback;
        }

        private static string Describe(Exception ex)
        {
            if (ex == null) return "";
            string text = ex.Message;
            Exception inner = ex.InnerException;
            if (inner != null) text += " (" + inner.Message + ")";
            return text;
        }

        private static string Clean(string text)
        {
            if (text == null) return "";
            string result = text.Trim();
            if (result.Length >= 2)
            {
                if ((result[0] == '"' && result[result.Length - 1] == '"')
                    || (result[0] == '“' && result[result.Length - 1] == '”'))
                {
                    result = result.Substring(1, result.Length - 2).Trim();
                }
            }
            if (result.StartsWith("```"))
            {
                int firstNewline = result.IndexOf('\n');
                if (firstNewline > 0) result = result.Substring(firstNewline + 1);
                if (result.EndsWith("```")) result = result.Substring(0, result.Length - 3);
                result = result.Trim();
            }
            return TextUtil.StripLeadingDash(result);
        }
    }
}
