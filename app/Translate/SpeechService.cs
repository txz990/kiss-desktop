using System;
using System.Speech.Synthesis;
using System.Text.RegularExpressions;
using System.Threading;

namespace KissDesktop
{
    /// <summary>
    /// 系统 TTS（Windows SAPI）。英文单词和整句都用它朗读，
    /// 不额外下载音频，也不增加后台进程。
    /// </summary>
    internal static class SpeechService
    {
        private static readonly object Sync = new object();
        private static SpeechSynthesizer _synth;
        private static Action _onDone;
        private static SynchronizationContext _context;

        public static bool IsSpeaking
        {
            get
            {
                lock (Sync)
                {
                    return _synth != null && _synth.State == SynthesizerState.Speaking;
                }
            }
        }

        public static void Speak(string text, string lang, Action onDone)
        {
            if (string.IsNullOrEmpty(text) || text.Trim().Length == 0)
            {
                if (onDone != null) onDone();
                return;
            }
            try
            {
                lock (Sync)
                {
                    EnsureSynth();
                    _synth.SpeakAsyncCancelAll();
                    SelectVoice(lang);
                    _onDone = onDone;
                    _context = SynchronizationContext.Current;
                    _synth.SpeakAsync(text.Trim());
                }
            }
            catch (Exception ex)
            {
                Log.Write("TTS 失败: " + ex.GetType().Name);
                if (onDone != null) onDone();
            }
        }

        public static void Stop()
        {
            try
            {
                lock (Sync)
                {
                    if (_synth != null) _synth.SpeakAsyncCancelAll();
                    _onDone = null;
                }
            }
            catch
            {
            }
        }

        private static void EnsureSynth()
        {
            if (_synth != null) return;
            _synth = new SpeechSynthesizer();
            _synth.Rate = 0;
            _synth.Volume = 100;
            _synth.SetOutputToDefaultAudioDevice();
            _synth.SpeakCompleted += OnSpeakCompleted;
        }

        private static void SelectVoice(string lang)
        {
            string prefix = "en";
            if (!string.IsNullOrEmpty(lang) && lang.Length >= 2)
                prefix = lang.Substring(0, 2).ToLowerInvariant();

            try
            {
                foreach (InstalledVoice voice in _synth.GetInstalledVoices())
                {
                    if (!voice.Enabled) continue;
                    if (voice.VoiceInfo.Culture.TwoLetterISOLanguageName.ToLowerInvariant() == prefix)
                    {
                        _synth.SelectVoice(voice.VoiceInfo.Name);
                        return;
                    }
                }
            }
            catch
            {
            }
        }

        private static void OnSpeakCompleted(object sender, SpeakCompletedEventArgs e)
        {
            Action callback;
            SynchronizationContext context;
            lock (Sync)
            {
                callback = _onDone;
                context = _context;
                _onDone = null;
            }
            if (callback == null) return;
            if (context != null)
                context.Post(delegate { callback(); }, null);
            else
                callback();
        }

        public static string GuessLang(string text, string fallback)
        {
            string value = text ?? "";
            if (Regex.IsMatch(value, "[぀-ヿ]")) return "ja-JP";
            if (Regex.IsMatch(value, "[가-힯]")) return "ko-KR";
            if (Regex.IsMatch(value, "[一-鿿]")) return "zh-CN";
            if (Regex.IsMatch(value, "[Ѐ-ӿ]")) return "ru-RU";
            return string.IsNullOrEmpty(fallback) ? "en-US" : fallback;
        }
    }
}
