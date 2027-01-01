using System;
using UnityEditor;
using UnityEngine;

namespace AutoBuilder.Editor
{
    [CreateAssetMenu(fileName = "AndroidConfigSO", menuName = "Auto Builder/AndroidConfigSO")]
    public class AndroidBuildConfigSO : ScriptableObject
    {
        private const string KeystorePasswordPrefKey = "AutoBuilder_Android_KeystorePassword";
        private const string KeyPasswordPrefKey = "AutoBuilder_Android_KeyPassword";
        private const string PentaSecretKeyPrefKey = "AutoBuilder_Android_PentaSecretKey";

        [SerializeField] private string applicationIdentifier = "";
        [SerializeField] private bool buildAppBundle;
        [SerializeField] private AndroidArchitecture targetArchitectures = AndroidArchitecture.ARM64;
        [SerializeField] private bool usePentaKeystore = true;
        [SerializeField] private string pentaServerUrl = "";
        [SerializeField] private string pentaGameSlug = "";
        [SerializeField] private string lastSyncedKeystoreSha256 = "";
        [SerializeField] private string lastSyncedCertSha256 = "";
        [SerializeField] private bool useCustomKeystore;
        [SerializeField] private string keystorePath = "";
        [SerializeField] private string keyAlias = "";
        [SerializeField] private bool autoInstallViaAdb = true;

        public string ApplicationIdentifier
        {
            get => applicationIdentifier;
            set => applicationIdentifier = value;
        }

        public bool BuildAppBundle
        {
            get => buildAppBundle;
            set => buildAppBundle = value;
        }

        public AndroidArchitecture TargetArchitectures
        {
            get => targetArchitectures;
            set => targetArchitectures = value;
        }

        public bool UsePentaKeystore
        {
            get => usePentaKeystore;
            set => usePentaKeystore = value;
        }

        public string PentaServerUrl
        {
            get => pentaServerUrl;
            set => pentaServerUrl = value;
        }

        public string PentaGameSlug
        {
            get => pentaGameSlug;
            set => pentaGameSlug = value;
        }

        public string LastSyncedKeystoreSha256
        {
            get => lastSyncedKeystoreSha256;
            set => lastSyncedKeystoreSha256 = value;
        }

        public string LastSyncedCertSha256
        {
            get => lastSyncedCertSha256;
            set => lastSyncedCertSha256 = value;
        }

        public string PentaSecretKey
        {
            get
            {
                var localAndroidSecret = EditorPrefs.GetString(PentaSecretKeyPrefKey, "");
                if (!string.IsNullOrWhiteSpace(localAndroidSecret))
                {
                    return localAndroidSecret.Trim();
                }

                return PentaSettingsReader.GetEditorSecretKey(GetEffectivePentaGameSlug());
            }
            set => EditorPrefs.SetString(PentaSecretKeyPrefKey, value?.Trim() ?? "");
        }

        public string GetEffectivePentaServerUrl()
        {
            if (!string.IsNullOrWhiteSpace(pentaServerUrl))
            {
                return pentaServerUrl.Trim().TrimEnd('/');
            }

            var fromSettings = PentaSettingsReader.GetServerUrl();
            if (!string.IsNullOrWhiteSpace(fromSettings))
            {
                return fromSettings.Trim().TrimEnd('/');
            }

            return "https://penta.zart-zurt.com";
        }

        public string GetEffectivePentaGameSlug()
        {
            if (!string.IsNullOrWhiteSpace(pentaGameSlug))
            {
                return pentaGameSlug.Trim();
            }

            var fromSettings = PentaSettingsReader.GetGameId();
            if (!string.IsNullOrWhiteSpace(fromSettings))
            {
                return fromSettings.Trim();
            }

            return string.IsNullOrWhiteSpace(Application.productName)
                ? "game"
                : Application.productName.Trim().ToLowerInvariant().Replace(" ", "-");
        }

        public string GetEffectivePentaSecretKey()
        {
            var envSecret = Environment.GetEnvironmentVariable("PENTA_SECRET_KEY");
            if (!string.IsNullOrWhiteSpace(envSecret))
            {
                return envSecret.Trim();
            }

            envSecret = Environment.GetEnvironmentVariable("AUTOBUILDER_PENTA_SECRET_KEY");
            if (!string.IsNullOrWhiteSpace(envSecret))
            {
                return envSecret.Trim();
            }

            return PentaSecretKey;
        }

        public bool UseCustomKeystore
        {
            get => useCustomKeystore;
            set => useCustomKeystore = value;
        }

        public string KeystorePath
        {
            get => keystorePath;
            set => keystorePath = value;
        }

        public string KeystorePassword
        {
            get
            {
                var envValue = Environment.GetEnvironmentVariable("UNITY_ANDROID_KEYSTORE_PASSWORD");
                if (!string.IsNullOrEmpty(envValue))
                {
                    return envValue;
                }

                envValue = Environment.GetEnvironmentVariable("AUTOBUILDER_ANDROID_KEYSTORE_PASSWORD");
                if (!string.IsNullOrEmpty(envValue))
                {
                    return envValue;
                }

                return EditorPrefs.GetString(KeystorePasswordPrefKey, "");
            }
            set => EditorPrefs.SetString(KeystorePasswordPrefKey, value ?? "");
        }

        public string KeyAlias
        {
            get => keyAlias;
            set => keyAlias = value;
        }

        public string KeyPassword
        {
            get
            {
                var envValue = Environment.GetEnvironmentVariable("UNITY_ANDROID_KEY_ALIAS_PASSWORD");
                if (!string.IsNullOrEmpty(envValue))
                {
                    return envValue;
                }

                envValue = Environment.GetEnvironmentVariable("AUTOBUILDER_ANDROID_KEY_PASSWORD");
                if (!string.IsNullOrEmpty(envValue))
                {
                    return envValue;
                }

                return EditorPrefs.GetString(KeyPasswordPrefKey, "");
            }
            set => EditorPrefs.SetString(KeyPasswordPrefKey, value ?? "");
        }

        public bool AutoInstallViaAdb
        {
            get => autoInstallViaAdb;
            set => autoInstallViaAdb = value;
        }
    }
}

