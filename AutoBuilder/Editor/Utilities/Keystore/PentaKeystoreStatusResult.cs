namespace AutoBuilder.Editor
{
    public class PentaKeystoreStatusResult
    {
        public bool RequestSucceeded { get; set; }
        public int StatusCode { get; set; }
        public bool Exists { get; set; }
        public string GameId { get; set; } = string.Empty;
        public string GameSlug { get; set; } = string.Empty;
        public string ErrorMessage { get; set; } = string.Empty;
        public PentaKeystoreMetadata Metadata { get; set; }
    }
}
