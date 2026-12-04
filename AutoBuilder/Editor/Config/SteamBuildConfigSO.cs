using UnityEditor;
using UnityEngine;

namespace AutoBuilder.Editor
{
    public enum SteamSubPlatform
    {
        Local,
        SteamDemo,
        SteamPlaytest,
        Steam
    }

    [CreateAssetMenu(fileName = "SteamConfigSO", menuName = "Auto Builder/SteamConfigSO")]
    public class SteamBuildConfigSO : ScriptableObject
    {
        private const string SteamPasswordPrefKey = "AutoBuilder_Steam_Password";
        private const string DriveClientIdPrefKey = "AutoBuilder_Drive_ClientId";
        private const string DriveClientSecretPrefKey = "AutoBuilder_Drive_ClientSecret";

        [SerializeField] private SteamSubPlatform subPlatform = SteamSubPlatform.Local;
        [SerializeField] private StandaloneScriptingBackend scriptingBackend = StandaloneScriptingBackend.Mono;
        [SerializeField] private Il2CppCompilerConfiguration il2CppCompilerConfig = Il2CppCompilerConfiguration.Release;
        [SerializeField] private bool autoZip = true;
        [SerializeField] private bool autoRun = true;
        [SerializeField] private bool autoUploadToDrive;
        [SerializeField] private GoogleDriveUploadMode driveUploadMode = GoogleDriveUploadMode.GoogleDriveApi;
        [SerializeField] private string driveFolderUrlOrId = "";
        [SerializeField] private string driveLocalSyncFolderPath = "";
        [SerializeField] private string driveRcloneRemotePath = "gdrive:Builds";
        [SerializeField] private string steamDemoSdkPath = "";
        [SerializeField] private string steamPlaytestSdkPath = "";
        [SerializeField] private string steamSdkPath = "";
        [SerializeField] private string steamUsername = "";
        [SerializeField] private uint steamDemoAppId = 4734900u;
        [SerializeField] private uint steamPlaytestAppId = 4734920u;
        [SerializeField] private uint steamAppId = 4593660u;
        [SerializeField] private uint steamLocalAppId = 480u;
        [SerializeField] private bool autoUploadToSteam = true;

        public SteamSubPlatform SubPlatform
        {
            get => subPlatform;
            set => subPlatform = value;
        }

        public bool AutoZip
        {
            get => autoZip;
            set => autoZip = value;
        }

        public bool AutoRun
        {
            get => autoRun;
            set => autoRun = value;
        }

        public string SteamDemoSdkPath
        {
            get => steamDemoSdkPath;
            set => steamDemoSdkPath = value;
        }

        public string SteamPlaytestSdkPath
        {
            get => steamPlaytestSdkPath;
            set => steamPlaytestSdkPath = value;
        }

        public string SteamSdkPath
        {
            get => steamSdkPath;
            set => steamSdkPath = value;
        }

        public string SteamUsername
        {
            get => steamUsername;
            set => steamUsername = value;
        }

        public string SteamPassword
        {
            get => EditorPrefs.GetString(SteamPasswordPrefKey, "");
            set => EditorPrefs.SetString(SteamPasswordPrefKey, value ?? "");
        }

        public uint SteamDemoAppId
        {
            get => steamDemoAppId;
            set => steamDemoAppId = value;
        }

        public uint SteamPlaytestAppId
        {
            get => steamPlaytestAppId;
            set => steamPlaytestAppId = value;
        }

        public uint SteamAppId
        {
            get => steamAppId;
            set => steamAppId = value;
        }

        public uint SteamLocalAppId
        {
            get => steamLocalAppId;
            set => steamLocalAppId = value;
        }

        public bool AutoUploadToSteam
        {
            get => autoUploadToSteam;
            set => autoUploadToSteam = value;
        }

        public StandaloneScriptingBackend ScriptingBackend
        {
            get => scriptingBackend;
            set => scriptingBackend = value;
        }

        public Il2CppCompilerConfiguration Il2CppCompilerConfig
        {
            get => il2CppCompilerConfig;
            set => il2CppCompilerConfig = value;
        }

        public bool AutoUploadToDrive
        {
            get => autoUploadToDrive;
            set => autoUploadToDrive = value;
        }

        public GoogleDriveUploadMode DriveUploadMode
        {
            get => driveUploadMode;
            set => driveUploadMode = value;
        }

        public string DriveFolderUrlOrId
        {
            get => driveFolderUrlOrId;
            set => driveFolderUrlOrId = value;
        }

        public string DriveLocalSyncFolderPath
        {
            get => driveLocalSyncFolderPath;
            set => driveLocalSyncFolderPath = value;
        }

        public string DriveRcloneRemotePath
        {
            get => driveRcloneRemotePath;
            set => driveRcloneRemotePath = value;
        }

        public string DriveClientId
        {
            get => EditorPrefs.GetString(DriveClientIdPrefKey, "");
            set => EditorPrefs.SetString(DriveClientIdPrefKey, value ?? "");
        }

        public string DriveClientSecret
        {
            get => EditorPrefs.GetString(DriveClientSecretPrefKey, "");
            set => EditorPrefs.SetString(DriveClientSecretPrefKey, value ?? "");
        }
    }
}

