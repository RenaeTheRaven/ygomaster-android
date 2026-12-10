// Minimal stand-ins for the System.Windows.Forms members YgoMasterClient uses.
// Message boxes go to logcat; file dialogs are not available in-game (they return Cancel,
// and the Android build reads/writes fixed folders instead); the clipboard is process-local
// until it is wired to Android's ClipboardManager.
using System;
using System.Collections.Specialized;

namespace System.Windows.Forms
{
    public enum DialogResult { None, OK, Cancel, Abort, Retry, Ignore, Yes, No }
    public enum MessageBoxButtons { OK, OKCancel, AbortRetryIgnore, YesNoCancel, YesNo, RetryCancel }
    public enum MessageBoxIcon { None = 0, Error = 16, Question = 32, Warning = 48, Information = 64 }

    public static class MessageBox
    {
        public static DialogResult Show(string text) { return Show(text, "", MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(string text, string caption) { return Show(text, caption, MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons) { return Show(text, caption, buttons, MessageBoxIcon.None); }
        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            YgoMasterAndroid.AndroidLog.Write(icon == MessageBoxIcon.Error ? 6 : 4, "[MessageBox] " + caption + ": " + text);
            return buttons == MessageBoxButtons.YesNo || buttons == MessageBoxButtons.YesNoCancel ? DialogResult.No : DialogResult.OK;
        }
    }

    public static class Clipboard
    {
        static string text;
        public static void SetText(string value) { text = value; YgoMasterAndroid.AndroidLog.Write(4, "[Clipboard] set " + (value == null ? 0 : value.Length) + " chars"); }
        public static string GetText() { return text ?? string.Empty; }
        public static bool ContainsText() { return !string.IsNullOrEmpty(text); }
        public static bool ContainsFileDropList() { return false; }
        public static StringCollection GetFileDropList() { return new StringCollection(); }
    }

    public abstract class CommonDialog : IDisposable
    {
        public string Title { get; set; }
        public DialogResult ShowDialog() { YgoMasterAndroid.AndroidLog.Write(4, "[Dialog] " + GetType().Name + " not available on Android"); return DialogResult.Cancel; }
        public DialogResult ShowDialog(object owner) { return ShowDialog(); }
        public void Dispose() { }
    }

    public abstract class FileDialog : CommonDialog
    {
        public string FileName { get; set; }
        public string[] FileNames { get { return string.IsNullOrEmpty(FileName) ? new string[0] : new[] { FileName }; } }
        public string Filter { get; set; }
        public int FilterIndex { get; set; }
        public string InitialDirectory { get; set; }
        public bool RestoreDirectory { get; set; }
        public string DefaultExt { get; set; }
        public bool AddExtension { get; set; }
        public bool CheckFileExists { get; set; }
        public bool CheckPathExists { get; set; }
    }

    public sealed class OpenFileDialog : FileDialog { public bool Multiselect { get; set; } }
    public sealed class SaveFileDialog : FileDialog { public bool OverwritePrompt { get; set; } }

    public sealed class FolderBrowserDialog : CommonDialog
    {
        public string SelectedPath { get; set; }
        public string Description { get; set; }
        public bool ShowNewFolderButton { get; set; }
        public bool UseDescriptionForTitle { get; set; }
    }
}
