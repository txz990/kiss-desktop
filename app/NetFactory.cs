using System;
using System.Net;
using System.Net.Http;

namespace KissDesktop
{
    /// <summary>
    /// 统一的 HttpClient 工厂。
    /// .NET Framework 的默认代理行为在「GUI 程序 + 本地代理工具」下不稳定，
    /// 这里显式读取 HTTPS_PROXY/HTTP_PROXY，读不到再用系统（IE/WinINET）代理。
    /// 实测不显式设置时，Google 会返回 429、MyMemory 直连失败。
    /// </summary>
    internal static class NetFactory
    {
        public const string UserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
            + "(KHTML, like Gecko) Chrome/122.0 Safari/537.36";

        public static HttpClient Create(int timeoutSeconds)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
            }

            HttpClientHandler handler = new HttpClientHandler();
            try
            {
                string envProxy = Environment.GetEnvironmentVariable("HTTPS_PROXY");
                if (string.IsNullOrEmpty(envProxy))
                    envProxy = Environment.GetEnvironmentVariable("HTTP_PROXY");
                if (!string.IsNullOrEmpty(envProxy))
                {
                    WebProxy proxy = new WebProxy(envProxy);
                    // 本地 Ollama / LM Studio 等不能走外部代理
                    proxy.BypassProxyOnLocal = true;
                    handler.Proxy = proxy;
                    handler.UseProxy = true;
                }
                else
                {
                    IWebProxy systemProxy = WebRequest.GetSystemWebProxy();
                    if (systemProxy != null)
                    {
                        systemProxy.Credentials = CredentialCache.DefaultCredentials;
                        handler.Proxy = systemProxy;
                        handler.UseProxy = true;
                    }
                }
            }
            catch
            {
                // 代理配置失败就退回直连，至少错误会明确暴露出来
            }

            HttpClient client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8");
            return client;
        }
    }
}
