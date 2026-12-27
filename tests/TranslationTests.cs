using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace KissDesktop
{
    internal sealed class TranslationTests : HttpMessageHandler
    {
        private const string Google = "translate.googleapis.com";
        private const string Memory = "api.mymemory.translated.net";
        private const string Index = "index-translate.bilibili.com";
        private const string Success = "{\"choices\":[{\"message\":{\"content\":\"你好，世界\"}}]}";
        private readonly List<string> hosts = new List<string>();
        private readonly Queue<string> replies = new Queue<string>();
        private readonly CancellationTokenSource cancel = new CancellationTokenSource();
        private string body;
        private string auth;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            hosts.Add(request.RequestUri.Host);
            auth = Convert.ToString(request.Headers.Authorization);
            body = request.Content == null ? "" : await request.Content.ReadAsStringAsync();
            string reply = replies.Dequeue();
            if (reply == "cancel") cancel.Cancel();
            ct.ThrowIfCancellationRequested();
            if (reply == "timeout") throw new TaskCanceledException();
            HttpStatusCode code = reply == "429" ? (HttpStatusCode)429 : HttpStatusCode.OK;
            return new HttpResponseMessage(code) { Content = new StringContent(reply) };
        }

        private TranslationResult Run(string type, string text, params string[] responses)
        {
            hosts.Clear();
            replies.Clear();
            foreach (string response in responses) replies.Enqueue(response);
            AppConfig cfg = new AppConfig();
            cfg.Engine.Type = type;
            cfg.Engine.Url = "https://custom.invalid/chat/completions";
            cfg.Engine.Key = "test-key";
            cfg.Engine.Model = "test-model";
            Config.Normalize(cfg);
            Check(cfg.Engine.Type == type, "engine config");
            using (HttpClient http = new HttpClient(this, false))
                return new Translator(http).RunAsync(text, cfg, cancel.Token).GetAwaiter().GetResult();
        }

        private void ExpectHosts(params string[] expected)
        {
            Check(string.Join(",", hosts) == string.Join(",", expected), "unexpected requests: " + string.Join(",", hosts));
        }

        private static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }

        private void Test()
        {
            TranslationResult result = Run("google", "Hello world", "429", "429", Success);
            ExpectHosts(Google, Memory, Index);
            Check(result.Text == "你好，世界", "double 429 fallback");
            Check(body.Contains("Simplified Chinese") && body.Contains("Hello world")
                && body.Contains("Index-Translate-9B") && !body.Contains("test-key") && auth == "", "public request");

            result = Run("google", "Hello", "[[[\"你好\"]]]");
            ExpectHosts(Google);
            Check(result.Text == "你好", "Google success");

            result = Run("google", "Hello", "timeout", "{\"responseStatus\":200,\"responseData\":{\"translatedText\":\"你好\"}}");
            ExpectHosts(Google, Memory);
            Check(result.Text == "你好", "timeout fallback");

            result = Run("google", "Hello", "[[]]", "429", "429");
            ExpectHosts(Google, Memory, Index);
            Check(!result.Ok && result.Error.Contains("Google: 译文为空") && result.Error.Contains("MyMemory: HTTP 429")
                && result.Error.Contains("Index-Translate: HTTP 429"), "all failed");

            result = Run("index", "你好", Success.Replace("你好，世界", "<think>omit</think>Hello"));
            ExpectHosts(Index);
            Check(result.Text == "Hello" && body.Contains("English") && auth == "", "Index direct");

            result = Run("index", "Hello", "{\"choices\":[]}");
            ExpectHosts(Index);
            Check(!result.Ok, "invalid completion");

            result = Run("mymemory", "Hello", "429");
            ExpectHosts(Memory);
            Check(!result.Ok, "standalone MyMemory");

            result = Run("custom", "Hello", "429");
            ExpectHosts("custom.invalid");
            Check(!result.Ok && auth == "Bearer test-key", "custom isolation");

            result = Run("google", "Hello", "429", "cancel");
            ExpectHosts(Google, Memory);
            Check(result.Error == "翻译已取消", "user cancellation");
        }

        public static int Main()
        {
            try
            {
                using (var tests = new TranslationTests()) tests.Test();
                Console.WriteLine("Translation tests passed (9 scenarios)");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }
    }
}
