namespace AutoBuilder.Editor
{
    public class PentaKeystoreOperationResult
    {
        public bool Succeeded { get; set; }
        public int StatusCode { get; set; }
        public string LocalPath { get; set; } = string.Empty;
        public string ErrorMessage { get; set; } = string.Empty;
        public PentaKeystoreMetadata Metadata { get; set; }
    }
}
