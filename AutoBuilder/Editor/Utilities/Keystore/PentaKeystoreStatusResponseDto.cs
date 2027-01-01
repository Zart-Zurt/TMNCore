using System;

namespace AutoBuilder.Editor
{
    [Serializable]
    public class PentaKeystoreStatusResponseDto
    {
        public bool exists;
        public string gameId = string.Empty;
        public string gameSlug = string.Empty;
        public string error = string.Empty;
        public PentaKeystoreMetadata keystore;
    }
}
