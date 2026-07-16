using System;

namespace ZplJet
{
    /// <summary>Print density in dots per millimeter.</summary>
    public enum Dpmm
    {
        /// <summary>6 dots/mm (152 dpi).</summary>
        D6 = 6,

        /// <summary>8 dots/mm (203 dpi) — the API default.</summary>
        D8 = 8,

        /// <summary>12 dots/mm (300 dpi).</summary>
        D12 = 12,

        /// <summary>24 dots/mm (600 dpi).</summary>
        D24 = 24,
    }

    /// <summary>Output file format.</summary>
    public enum LabelFormat
    {
        /// <summary>PDF output — the API default.</summary>
        Pdf,

        /// <summary>PNG output.</summary>
        Png,
    }

    /// <summary>
    /// Parameters for <c>POST /v1/convert</c>. Unset optional values are
    /// omitted from the request so the API defaults apply — see
    /// https://zpljet.com/docs/api-reference for the canonical reference.
    /// </summary>
    public sealed class ConvertRequest
    {
        /// <summary>Creates a request for the given ZPL.</summary>
        /// <param name="zpl">
        /// Raw ZPL — one or more <c>^XA…^XZ</c> label blocks. Must start with
        /// <c>^XA</c> (or <c>~DG</c>) and end with <c>^XZ</c>. Graphics must
        /// use uncompressed ASCII <c>^GF</c>/<c>~DG</c> data, up to 256 KB
        /// decoded. Max 512 KB total.
        /// </param>
        public ConvertRequest(string zpl)
        {
            if (string.IsNullOrEmpty(zpl))
            {
                throw new ArgumentException("ZPL must not be empty.", nameof(zpl));
            }
            Zpl = zpl;
        }

        /// <summary>The raw ZPL to render.</summary>
        public string Zpl { get; }

        /// <summary>Print density. Defaults to <see cref="Dpmm.D8"/> (203 dpi).</summary>
        public Dpmm? Dpmm { get; set; }

        /// <summary>Physical label width in millimeters. Defaults to 101.6 (4 in).</summary>
        public double? WidthMm { get; set; }

        /// <summary>Physical label height in millimeters. Defaults to 152.4 (6 in).</summary>
        public double? HeightMm { get; set; }

        /// <summary>Output format. Defaults to <see cref="LabelFormat.Pdf"/>.</summary>
        public LabelFormat? Format { get; set; }
    }

    /// <summary>
    /// Result of <see cref="ZplJetClient.ConvertAsync"/> — the raw file bytes.
    /// Nothing is stored server-side.
    /// </summary>
    public sealed class LabelData
    {
        internal LabelData(byte[] data, string contentType, string id)
        {
            Data = data;
            ContentType = contentType;
            Id = id;
        }

        /// <summary>The rendered file bytes (PDF or PNG).</summary>
        public byte[] Data { get; }

        /// <summary><c>application/pdf</c> or <c>image/png</c>.</summary>
        public string ContentType { get; }

        /// <summary>Conversion id (from the <c>X-Conversion-Id</c> response header).</summary>
        public string Id { get; }
    }

    /// <summary>
    /// Result of <see cref="ZplJetClient.ConvertToUrlAsync"/> — the file is
    /// hosted by ZPLJet (paid plans) and served via a public link.
    /// </summary>
    public sealed class HostedLabel
    {
        internal HostedLabel(
            string id,
            string url,
            int pages,
            int retentionDays,
            DateTimeOffset expiresAt)
        {
            Id = id;
            Url = url;
            Pages = pages;
            RetentionDays = retentionDays;
            ExpiresAt = expiresAt;
        }

        /// <summary>Conversion id.</summary>
        public string Id { get; }

        /// <summary>Public URL to the hosted file. Works until the file is deleted at <see cref="ExpiresAt"/>.</summary>
        public string Url { get; }

        /// <summary>Number of pages rendered (one per <c>^XA…^XZ</c> block).</summary>
        public int Pages { get; }

        /// <summary>How many days the file is retained.</summary>
        public int RetentionDays { get; }

        /// <summary>When the hosted file is deleted and its URL stops working (UTC).</summary>
        public DateTimeOffset ExpiresAt { get; }
    }
}
