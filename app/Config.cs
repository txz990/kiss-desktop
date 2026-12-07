using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace KissDesktop
{
    public sealed class EngineConfig
    {
        /// <summary>youdao / microsoft / google / custom</summary>
        public string Type { get; set; }
        public string Url { get; set; }
        public string Key { get; set; }
        public string Model { get; set; }

        public EngineConfig()
        {
            Type = "google";
            Url = "";
            Key = "";
            Model = "";
        }
    }

    public sealed class AppConfig
    {
        public EngineConfig Engine { get; set; }
        public Hotkey Hotkey { get; set; }
        /// <summary>auto / zh-CN / en / ja / ko / fr / de / es / ru</summary>
        public string TargetLang { get; set; }
        public bool AutoLaunch { get; set; }
        public bool AutoSpeak { get; set; }

        public AppConfig()
        {
            Engine = new EngineConfig();
            Hotkey = new Hotkey();
            TargetLang = "auto";
            AutoLaunch = false;
            AutoSpeak = false;
        }

        public AppConfig Clone()
        {
            AppConfig copy = new AppConfig();
            copy.Engine.Type = Engine == null ? "google" : Engine.Type;
            copy.Engine.Url = Engine == null ? "" : Engine.Url;
            copy.Engine.Key = Engine == null ? "" : Engine.Key;
            copy.Engine.Model = Engine == null ? "" : Engine.Model;
            copy.Hotkey = Hotkey == null ? new Hotkey() : Hotkey.Clone();
            copy.TargetLang = TargetLang;
            copy.AutoLaunch = AutoLaunch;
            copy.AutoSpeak = AutoSpeak;
            return copy;
        }
    }

    internal static class Config
    {
        private static readonly JavaScriptSerializer Ser = new JavaScriptSerializer();
        private static readonly string[] EngineTypes = { "google", "mymemory", "custom" };
        private static readonly string[] TargetLangs = { "auto", "zh-CN", "en", "ja", "ko", "fr", "de", "es", "ru" };

        public static string DirectoryPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "kiss-desktop");
            }
        }

        public static string FilePath
        {
            get { return Path.Combine(DirectoryPath, "config.json"); }
        }

        public static string OldElectronConfigPath
        {
            get { return Path.Combine(DirectoryPath, "kiss-desktop.json"); }
        }

        public static AppConfig Load()
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                if (File.Exists(FilePath))
                {
                    AppConfig cfg = Ser.Deserialize<AppConfig>(File.ReadAllText(FilePath, Encoding.UTF8));
                    if (cfg == null) cfg = new AppConfig();
                    Normalize(cfg);
                    return cfg;
                }

                // 首次运行：尝试继承旧 Electron 版的引擎 / 热键 / 自启动设置
                if (File.Exists(OldElectronConfigPath))
                {
                    AppConfig migrated = MigrateOldConfig();
                    if (migrated != null)
                    {
                        Normalize(migrated);
                        Save(migrated);
                        Log.Write("已从旧版配置迁移");
                        return migrated;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("读取配置失败", ex);
                try
                {
                    if (File.Exists(FilePath))
                        File.Copy(FilePath, FilePath + ".bad", true);
                }
                catch
                {
                }
            }

            AppConfig fresh = new AppConfig();
            Normalize(fresh);
            return fresh;
        }

        public static void Save(AppConfig cfg)
        {
            try
            {
                Normalize(cfg);
                Directory.CreateDirectory(DirectoryPath);
                string json = Ser.Serialize(cfg);
                File.WriteAllText(FilePath, json, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Log.Error("保存配置失败", ex);
            }
        }

        public static void Normalize(AppConfig cfg)
        {
            if (cfg == null) return;
            if (cfg.Engine == null) cfg.Engine = new EngineConfig();
            if (cfg.Hotkey == null) cfg.Hotkey = new Hotkey();

            cfg.Engine.Type = (cfg.Engine.Type ?? "").Trim().ToLowerInvariant();
            // 旧版默认的 youdao / microsoft 免费端点已经失效，统一迁移到 Google
            if (cfg.Engine.Type == "youdao" || cfg.Engine.Type == "microsoft")
                cfg.Engine.Type = "google";
            if (Array.IndexOf(EngineTypes, cfg.Engine.Type) < 0) cfg.Engine.Type = "google";
            cfg.Engine.Url = (cfg.Engine.Url ?? "").Trim();
            cfg.Engine.Key = (cfg.Engine.Key ?? "").Trim();
            cfg.Engine.Model = (cfg.Engine.Model ?? "").Trim();

            if (Array.IndexOf(TargetLangs, cfg.TargetLang) < 0) cfg.TargetLang = "auto";
            if (cfg.TargetLang == null) cfg.TargetLang = "auto";

            string hkError;
            if (!cfg.Hotkey.Validate(out hkError))
            {
                cfg.Hotkey = new Hotkey();
            }
        }

        // ── 旧 Electron 配置迁移 ─────────────────────────────────────────
        private static AppConfig MigrateOldConfig()
        {
            try
            {
                Dictionary<string, object> root =
                    Ser.DeserializeObject(File.ReadAllText(OldElectronConfigPath, Encoding.UTF8))
                    as Dictionary<string, object>;
                if (root == null) return null;

                Dictionary<string, object> cfg = GetDict(root, "config");
                if (cfg == null) cfg = root;

                AppConfig result = new AppConfig();

                Dictionary<string, object> engine = GetDict(cfg, "engine");
                if (engine != null)
                {
                    string apiType = GetString(engine, "apiType");
                    string type;
                    if (apiType == "YoudaoFree" || apiType == "Microsoft"
                        || apiType == "Google" || apiType == "Google2")
                        type = "google";
                    else if (string.IsNullOrEmpty(apiType))
                        type = "google";
                    else
                        type = "custom";

                    result.Engine.Type = type;
                    if (type == "custom")
                    {
                        result.Engine.Url = GetString(engine, "url");
                        result.Engine.Key = GetString(engine, "key");
                        result.Engine.Model = GetString(engine, "model");
                    }
                }

                Dictionary<string, object> hk = GetDict(cfg, "hotkey");
                if (hk != null)
                {
                    Hotkey h = new Hotkey();
                    h.Alt = GetBool(hk, "alt");
                    h.Ctrl = GetBool(hk, "ctrl");
                    h.Shift = GetBool(hk, "shift");
                    h.Key = Hotkey.ScanCodeToKey(GetInt(hk, "keycode", (int)Keys.D));
                    string err;
                    if (h.Validate(out err)) result.Hotkey = h;
                }

                result.AutoLaunch = GetBool(cfg, "autoLaunch");

                Dictionary<string, object> pronounce = GetDict(cfg, "pronounce");
                if (pronounce != null) result.AutoSpeak = GetBool(pronounce, "auto");

                return result;
            }
            catch (Exception ex)
            {
                Log.Error("迁移旧配置失败", ex);
                return null;
            }
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> parent, string key)
        {
            if (parent == null) return null;
            object value;
            if (!parent.TryGetValue(key, out value)) return null;
            return value as Dictionary<string, object>;
        }

        private static string GetString(Dictionary<string, object> parent, string key)
        {
            if (parent == null) return "";
            object value;
            if (!parent.TryGetValue(key, out value) || value == null) return "";
            return value.ToString();
        }

        private static bool GetBool(Dictionary<string, object> parent, string key)
        {
            if (parent == null) return false;
            object value;
            if (!parent.TryGetValue(key, out value) || value == null) return false;
            if (value is bool) return (bool)value;
            bool parsed;
            if (bool.TryParse(value.ToString(), out parsed)) return parsed;
            return false;
        }

        private static int GetInt(Dictionary<string, object> parent, string key, int fallback)
        {
            if (parent == null) return fallback;
            object value;
            if (!parent.TryGetValue(key, out value) || value == null) return fallback;
            try
            {
                if (value is int) return (int)value;
                if (value is long) return (int)(long)value;
                if (value is double) return (int)(double)value;
                int parsed;
                if (int.TryParse(value.ToString(), out parsed)) return parsed;
            }
            catch
            {
            }
            return fallback;
        }
    }
}
