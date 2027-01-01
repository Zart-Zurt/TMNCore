using System;

namespace AutoBuilder.Editor
{
    [Serializable]
    public class PentaKeystoreUploadRequestDto
    {
        public string fileName = string.Empty;
        public string keyAlias = string.Empty;
        public string keystoreBase64 = string.Empty;
        public string keystorePassword = string.Empty;
        public string keyPassword = string.Empty;
        public string fileSha256 = string.Empty;
        public string certSha256 = string.Empty;
        public string certSha1 = string.Empty;
        public string distinguishedName = string.Empty;
        public string keystoreFormat = "PKCS12";
    }
}
