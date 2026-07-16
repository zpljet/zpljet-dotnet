using System;

namespace ZplJet
{
    /// <summary>Options for constructing a <see cref="ZplJetClient"/>.</summary>
    public sealed class ZplJetClientOptions
    {
        /// <summary>Required API key. Keep it server-side.</summary>
        public string ApiKey { get; set; } = "";

        /// <summary>API origin. Defaults to <c>https://api.zpljet.com</c>.</summary>
        public string BaseUrl { get; set; } = "https://api.zpljet.com";

        /// <summary>Per-attempt timeout. Defaults to 60 seconds.</summary>
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);

        /// <summary>Allows plaintext HTTP to non-loopback hosts. Defaults to false.</summary>
        public bool AllowInsecureHttp { get; set; } = false;

        /// <summary>Automatic retry count. Defaults to 2; set 0 to disable.</summary>
        public int MaxRetries { get; set; } = 2;

        /// <summary>Custom HTTP handler. The caller owns its lifetime.</summary>
        public System.Net.Http.HttpMessageHandler? HttpMessageHandler { get; set; }
    }
}
