using System;

namespace AutoBuilder.Editor
{
    [Serializable]
    public class PentaKeystoreMetadata
    {
        public string id = string.Empty;
        public string fileName = string.Empty;
        public string keyAlias = string.Empty;
        public string fileSha256 = string.Empty;
        public int fileSizeBytes;
        public string certSha256 = string.Empty;
        public string certSha1 = string.Empty;
        public string distinguishedName = string.Empty;
        public string keystoreFormat = string.Empty;
        public bool isLocked;
        public string createdByLabel = string.Empty;
        public string createdAt = string.Empty;
    }
}
