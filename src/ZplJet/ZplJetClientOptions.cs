using System;

namespace ZplJet
{
    /// <summary>Options for constructing a <see cref="ZplJetClient"/>.</summary>
    public sealed class ZplJetClientOptions
    {
        /// <summary>
        /// Your ZPLJet API key (<c>zpl_…</c>), created in the dashboard at
        /// https://zpljet.com/dashboard. Keep it server-side. Required.
        /// </summary>
        public string ApiKey { get; set; } = "";

        /// <summary>API origin. Defaults to <c>https://api.zpljet.com</c>.</summary>
        public string BaseUrl { get; set; } = "https://api.zpljet.com";

        /// <summary>Per-attempt timeout. Defaults to 60 seconds.</summary>
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);

        /// <summary>
        /// Allow a plaintext <c>http://</c> base URL to a non-loopback host.
        /// Off by default so the API key is never sent over an unencrypted
        /// connection by mistake. Loopback hosts are always allowed over http.
        /// </summary>
        public bool AllowInsecureHttp { get; set; } = false;

        /// <summary>
        /// How many times a failed request is automatically retried (rate
        /// limits, transient 5xx, network errors). Defaults to 2. Set 0 to
        /// disable.
        /// </summary>
        public int MaxRetries { get; set; } = 2;

        /// <summary>
        /// Custom <see cref="System.Net.Http.HttpMessageHandler"/> for proxies,
        /// instrumentation, or tests. The caller owns its lifetime. Redirects
        /// are disabled automatically for <see cref="System.Net.Http.HttpClientHandler"/>.
        /// </summary>
        public System.Net.Http.HttpMessageHandler? HttpMessageHandler { get; set; }
    }
}
