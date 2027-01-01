using System;

namespace AutoBuilder.Editor
{
    [Serializable]
    public class PentaKeystoreSecretPayload : PentaKeystoreMetadata
    {
        public string keystoreBase64 = string.Empty;
        public string keystorePassword = string.Empty;
        public string keyPassword = string.Empty;
    }
}
