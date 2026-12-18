#if PROBES
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote
{
    public partial class MainWindow
    {
        internal static int VerifyCoverage(string outDir)
        {
            return CoverageProbeRunner.Run(outDir);
        }
    }

    internal static class CoverageProbeRunner
    {
        static readonly Regex PlaceholderRegex = new Regex(@"\{[0-9]+(?::[^}]*)?\}", RegexOptions.CultureInvariant);

        internal static int Run(string outDir)
        {
            if (String.IsNullOrWhiteSpace(outDir))
            {
                return 2;
            }

            Directory.CreateDirectory(outDir);
            string logPath = Path.Combine(outDir, "coverage-probe.txt");
            string passPath = Path.Combine(outDir, "coverage-PASS.txt");
            string failPath = Path.Combine(outDir, "coverage-FAIL.txt");
            string tempRoot = Path.Combine(outDir, "coverage-tmp-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempRoot);
            MoveAside(passPath, tempRoot, "stale-PASS.txt");
            MoveAside(failPath, tempRoot, "stale-FAIL.txt");

            List<string> lines = new List<string>();
            List<string> failures = new List<string>();
            List<string> findings = new List<string>();

            bool prevSelfTest = Program.IsSelfTest;
            string prevTestPrefs = MainWindow.TestPreferencesPath;
            MainWindow prevActiveWindow = DocumentActivation.ActiveWindow;
            Program.IsSelfTest = true;
            MainWindow.TestPreferencesPath = Path.Combine(tempRoot, "probe-preferences.json");

            try
            {
                if (SynchronizationContext.Current == null)
                {
                    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                }
                if (Application.Current == null)
                {
                    new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                }
                else
                {
                    Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                }

                RunSection("localization", delegate { VerifyLocalization(lines, failures, findings); }, lines, failures);
                RunSection("emoji-shortcodes", delegate { VerifyEmojiShortcodes(tempRoot, lines, failures); }, lines, failures);
                RunSection("app-data-paths", delegate { VerifyAppDataPaths(tempRoot, lines, failures, findings); }, lines, failures);
                RunSection("folder-tree", delegate { VerifyFolderTree(tempRoot, lines, failures, findings); }, lines, failures);
                RunSection("sidebar-search", delegate { VerifySidebarSearch(tempRoot, lines, failures, findings); }, lines, failures);
                RunSection("document-activation", delegate { VerifyDocumentActivation(tempRoot, lines, failures); }, lines, failures);
            }
            catch (Exception ex)
            {
                failures.Add("Unhandled exception: " + ex.ToString());
                lines.Add("FATAL: " + ex.ToString());
            }
            finally
            {
                CloseAllWindows();
                DocumentActivation.ActiveWindow = prevActiveWindow;
                MainWindow.TestPreferencesPath = prevTestPrefs;
                Program.IsSelfTest = prevSelfTest;
            }

            if (findings.Count > 0)
            {
                lines.Add("");
                lines.Add("FINDINGS:");
                for (int i = 0; i < findings.Count; i++)
                {
                    lines.Add("  - " + findings[i]);
                }
            }

            File.WriteAllLines(logPath, lines.ToArray(), Encoding.UTF8);
            if (failures.Count == 0)
            {
                File.WriteAllText(passPath, "PASS (" + lines.Count.ToString(CultureInfo.InvariantCulture) + " log lines, " + findings.Count.ToString(CultureInfo.InvariantCulture) + " findings)", Encoding.UTF8);
                return 0;
            }

            File.WriteAllLines(failPath, failures.ToArray(), Encoding.UTF8);
            return 1;
        }

        static void RunSection(string name, Action body, List<string> lines, List<string> failures)
        {
            lines.Add("=== " + name + " ===");
            int before = failures.Count;
            try
            {
                body();
            }
            catch (Exception ex)
            {
                failures.Add("[" + name + "] Exception: " + ex.GetType().Name + ": " + ex.Message);
                lines.Add("  FAIL exception: " + ex.ToString());
            }
            lines.Add("  section-result: " + (failures.Count == before ? "PASS" : "FAIL"));
        }

        static void Check(bool condition, string label, List<string> lines, List<string> failures)
        {
            lines.Add("  " + (condition ? "OK" : "FAIL") + ": " + label);
            if (!condition)
            {
                failures.Add(label);
            }
        }

        static void MoveAside(string path, string tempRoot, string targetName)
        {
            try
            {
                if (File.Exists(path))
                {
                    string dest = Path.Combine(tempRoot, targetName);
                    if (!File.Exists(dest))
                    {
                        File.Move(path, dest);
                    }
                }
            }
            catch
            {
            }
        }

        static void Pump()
        {
            DispatcherFrame frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.ContextIdle,
                new DispatcherOperationCallback(delegate(object unused)
                {
                    frame.Continue = false;
                    return null;
                }),
                null);
            Dispatcher.PushFrame(frame);
        }

        static bool PumpUntil(Func<bool> predicate, int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                Pump();
                if (predicate())
                {
                    return true;
                }
                Thread.Sleep(15);
            }
            Pump();
            return predicate();
        }

        static BindingFlags AnyFlags()
        {
            return BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        }

        static object Field(object target, Type type, string name)
        {
            Type current = type != null ? type : target.GetType();
            while (current != null)
            {
                FieldInfo info = current.GetField(name, AnyFlags());
                if (info != null)
                {
                    return info.GetValue(target);
                }
                current = current.BaseType;
            }
            throw new MissingFieldException((type != null ? type : target.GetType()).FullName, name);
        }

        static void SetField(object target, Type type, string name, object value)
        {
            Type current = type != null ? type : target.GetType();
            while (current != null)
            {
                FieldInfo info = current.GetField(name, AnyFlags());
                if (info != null)
                {
                    info.SetValue(target, value);
                    return;
                }
                current = current.BaseType;
            }
            throw new MissingFieldException((type != null ? type : target.GetType()).FullName, name);
        }

        static object Call(object target, Type type, string name, params object[] args)
        {
            Type owner = type != null ? type : target.GetType();
            MethodInfo[] methods = owner.GetMethods(AnyFlags());
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (m.Name != name)
                {
                    continue;
                }
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != args.Length)
                {
                    continue;
                }
                bool match = true;
                for (int j = 0; j < ps.Length; j++)
                {
                    if (args[j] != null && !ps[j].ParameterType.IsAssignableFrom(args[j].GetType()))
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                {
                    return m.Invoke(target, args);
                }
            }
            throw new MissingMethodException(owner.FullName, name);
        }

        static MainWindow OpenOffscreenWindow()
        {
            MainWindow window = new MainWindow();
            window.Show();
            Pump();
            return window;
        }

        static void DiscardWindow(MainWindow window)
        {
            if (window == null)
            {
                return;
            }
            try
            {
                IList docs = Field(window, typeof(MainWindow), "documents") as IList;
                if (docs != null)
                {
                    for (int i = 0; i < docs.Count; i++)
                    {
                        object tab = docs[i];
                        if (tab == null)
                        {
                            continue;
                        }
                        object tabText = PropOrFieldOrNull(tab, "Text");
                        SetPropOrFieldIfExists(tab, "Saved", tabText);
                        SetPropOrFieldIfExists(tab, "Recovered", false);
                        object tabMode = PropOrFieldOrNull(tab, "TextMode");
                        if (tabMode != null)
                        {
                            SetPropOrFieldIfExists(tab, "SavedTextMode", tabMode);
                        }
                    }
                }
                object editorText = ((SourceEditor)Field(window, typeof(MainWindow), "source")).Text;
                SetFieldIfExists(window, "saved", editorText);
                SetFieldIfExists(window, "recoveredDocument", false);
                SetFieldIfExists(window, "sourceSnapshotDirty", false);
                SetFieldIfExists(window, "savedTextMode", PropOrFieldOrNull(window, "PlainText"));
            }
            catch
            {
            }
            try
            {
                window.Close();
                Pump();
            }
            catch
            {
            }
        }

        static object PropOrFieldOrNull(object target, string name)
        {
            Type current = target.GetType();
            while (current != null)
            {
                PropertyInfo prop = current.GetProperty(name, AnyFlags());
                if (prop != null)
                {
                    return prop.GetValue(target, null);
                }
                FieldInfo info = current.GetField(name, AnyFlags());
                if (info != null)
                {
                    return info.GetValue(target);
                }
                current = current.BaseType;
            }
            return null;
        }

        static void SetPropOrFieldIfExists(object target, string name, object value)
        {
            Type current = target.GetType();
            while (current != null)
            {
                PropertyInfo prop = current.GetProperty(name, AnyFlags());
                if (prop != null && prop.CanWrite)
                {
                    prop.SetValue(target, value, null);
                    return;
                }
                FieldInfo info = current.GetField(name, AnyFlags());
                if (info != null)
                {
                    info.SetValue(target, value);
                    return;
                }
                current = current.BaseType;
            }
        }

        static void SetFieldIfExists(object target, string name, object value)
        {
            Type current = target.GetType();
            while (current != null)
            {
                FieldInfo info = current.GetField(name, AnyFlags());
                if (info != null)
                {
                    info.SetValue(target, value);
                    return;
                }
                current = current.BaseType;
            }
        }

        static void CloseAllWindows()
        {
            if (Application.Current == null)
            {
                return;
            }
            List<MainWindow> copy = new List<MainWindow>();
            foreach (Window w in Application.Current.Windows)
            {
                MainWindow mw = w as MainWindow;
                if (mw != null)
                {
                    copy.Add(mw);
                }
            }
            for (int i = 0; i < copy.Count; i++)
            {
                DiscardWindow(copy[i]);
            }
        }

        static List<string> ExtractPlaceholders(string value)
        {
            List<string> list = new List<string>();
            if (String.IsNullOrEmpty(value))
            {
                return list;
            }
            MatchCollection matches = PlaceholderRegex.Matches(value);
            for (int i = 0; i < matches.Count; i++)
            {
                list.Add(matches[i].Value);
            }
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        static bool SameStringList(List<string> left, List<string> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }
            for (int i = 0; i < left.Count; i++)
            {
                if (!String.Equals(left[i], right[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }
            return true;
        }

        static void VerifyLocalization(List<string> lines, List<string> failures, List<string> findings)
        {
            string[] codes = (string[])Field(null, typeof(MainWindow), "languageCodes");
            Check(
                codes != null && codes.Length == 5 &&
                codes[0] == "ko" && codes[1] == "en" && codes[2] == "ja" &&
                codes[3] == "zh-CN" && codes[4] == "zh-TW",
                "Localization languageCodes match ko, en, ja, zh-CN, zh-TW",
                lines,
                failures);

            Dictionary<string, string[]> table = (Dictionary<string, string[]>)Call(null, typeof(MainWindow), "EnsureTranslations");
            Check(table != null && table.Count > 0, "EnsureTranslations returns populated dictionary (" + (table != null ? table.Count.ToString(CultureInfo.InvariantCulture) : "0") + " keys)", lines, failures);
            if (table == null)
            {
                return;
            }

            int emptyFailures = 0;
            int placeholderFailures = 0;
            int arityFailures = 0;
            Dictionary<string, List<string>> englishReverseMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            foreach (KeyValuePair<string, string[]> entry in table)
            {
                string koKey = entry.Key;
                string[] translated = entry.Value;
                if (String.IsNullOrWhiteSpace(koKey))
                {
                    emptyFailures++;
                    failures.Add("Localization empty Korean key detected");
                    continue;
                }
                if (translated == null || translated.Length != 4)
                {
                    arityFailures++;
                    failures.Add("Localization row arity != 4 for key: " + koKey);
                    continue;
                }

                List<string> expectedPlaceholders = ExtractPlaceholders(koKey);
                if (!String.IsNullOrEmpty(translated[0]))
                {
                    List<string> collisionKeys;
                    if (!englishReverseMap.TryGetValue(translated[0], out collisionKeys))
                    {
                        collisionKeys = new List<string>();
                        englishReverseMap[translated[0]] = collisionKeys;
                    }
                    collisionKeys.Add(koKey);
                }

                for (int i = 0; i < 4; i++)
                {
                    string lang = codes != null && i + 1 < codes.Length ? codes[i + 1] : "lang#" + (i + 1).ToString(CultureInfo.InvariantCulture);
                    string text = translated[i];
                    if (String.IsNullOrWhiteSpace(text))
                    {
                        emptyFailures++;
                        failures.Add("Localization empty translation [" + lang + "] for key: " + koKey);
                        continue;
                    }
                    List<string> actualPlaceholders = ExtractPlaceholders(text);
                    if (!SameStringList(expectedPlaceholders, actualPlaceholders))
                    {
                        placeholderFailures++;
                        failures.Add("Localization placeholder mismatch [" + lang + "] for key \"" + koKey + "\" -> \"" + text + "\"");
                    }
                    string viaApi = MainWindow.TranslatedText(lang, koKey);
                    if (!String.Equals(viaApi, text, StringComparison.Ordinal))
                    {
                        failures.Add("TranslatedText mismatch [" + lang + "] for key: " + koKey);
                    }
                }

                if (!String.Equals(MainWindow.TranslatedText("ko", koKey), koKey, StringComparison.Ordinal))
                {
                    failures.Add("TranslatedText(ko) modified Korean key: " + koKey);
                }
            }

            Check(emptyFailures == 0, "All translation keys have non-empty values across all 5 languages (empty=" + emptyFailures.ToString(CultureInfo.InvariantCulture) + ")", lines, failures);
            Check(arityFailures == 0, "All translation rows have 4 non-Korean target entries (badArity=" + arityFailures.ToString(CultureInfo.InvariantCulture) + ")", lines, failures);
            Check(placeholderFailures == 0, "All translation rows preserve exact {0}/{1}... placeholders from Korean source (mismatches=" + placeholderFailures.ToString(CultureInfo.InvariantCulture) + ")", lines, failures);

            Check(ShortcutCatalog.Commands.Count > 0, "Shortcut catalog present for localization check", lines, failures);
            if (codes != null)
            {
                bool allShortcutsOk = true;
                foreach (var command in ShortcutCatalog.Commands)
                {
                    string label = command.LabelKey;
                    for (int c = 0; c < codes.Length; c++)
                    {
                        string rendered = MainWindow.TranslatedText(codes[c], label);
                        if (String.IsNullOrWhiteSpace(rendered))
                        {
                            allShortcutsOk = false;
                            failures.Add("Shortcut label \"" + label + "\" empty in " + codes[c]);
                        }
                    }
                }
                Check(allShortcutsOk, "Every shortcut catalog label renders in all 5 languages", lines, failures);
            }

            foreach (KeyValuePair<string, List<string>> pair in englishReverseMap)
            {
                if (pair.Value.Count > 1)
                {
                    findings.Add("Localization duplicate English translation \"" + pair.Key + "\" shared by Korean keys: " + String.Join(" | ", pair.Value.ToArray()));
                }
            }
        }

        static object PropOrField(object target, string name)
        {
            Type current = target.GetType();
            while (current != null)
            {
                PropertyInfo prop = current.GetProperty(name, AnyFlags());
                if (prop != null)
                {
                    return prop.GetValue(target, null);
                }
                FieldInfo field = current.GetField(name, AnyFlags());
                if (field != null)
                {
                    return field.GetValue(target);
                }
                current = current.BaseType;
            }
            throw new MissingMemberException(target.GetType().FullName, name);
        }

        static void VerifyEmojiShortcodes(string tempRoot, List<string> lines, List<string> failures)
        {
            string smile = EmojiShortcodes.Lookup("smile");
            string rocket = EmojiShortcodes.Lookup("rocket");
            string plusOne = EmojiShortcodes.Lookup("+1");
            string minusOne = EmojiShortcodes.Lookup("-1");

            Check(!String.IsNullOrEmpty(smile) && smile != ":smile:", "EmojiShortcodes.Lookup(smile) returns non-empty glyph", lines, failures);
            Check(!String.IsNullOrEmpty(rocket) && rocket != ":rocket:", "EmojiShortcodes.Lookup(rocket) returns non-empty glyph", lines, failures);
            Check(!String.IsNullOrEmpty(plusOne) && !String.IsNullOrEmpty(minusOne), "EmojiShortcodes.Lookup(+1/-1) resolves sign shortcodes", lines, failures);
            Check(EmojiShortcodes.Lookup("unknown_shortcode_xyz") == null, "EmojiShortcodes.Lookup returns null for unknown code", lines, failures);
            Check(EmojiShortcodes.Lookup("Smile") == null, "EmojiShortcodes.Lookup is lowercase/case-sensitive", lines, failures);

            Check(
                EmojiShortcodes.IsNameChar('a') && EmojiShortcodes.IsNameChar('z') &&
                EmojiShortcodes.IsNameChar('0') && EmojiShortcodes.IsNameChar('9') &&
                EmojiShortcodes.IsNameChar('_') && EmojiShortcodes.IsNameChar('+') &&
                EmojiShortcodes.IsNameChar('-'),
                "IsNameChar accepts [a-z0-9_+-]",
                lines,
                failures);
            Check(
                !EmojiShortcodes.IsNameChar('A') && !EmojiShortcodes.IsNameChar(':') &&
                !EmojiShortcodes.IsNameChar(' ') && !EmojiShortcodes.IsNameChar('/') &&
                !EmojiShortcodes.IsNameChar('.') && !EmojiShortcodes.IsNameChar('!'),
                "IsNameChar rejects uppercase, colon, space, slash, dot, punctuation",
                lines,
                failures);

            int end;
            Check(MarkdownPlainText.EmojiAt(":smile:!", 0, out end) && end == 7, "EmojiAt matches :smile: at punctuation boundary", lines, failures);
            Check(!MarkdownPlainText.EmojiAt(":unknown_shortcode_xyz:", 0, out end), "EmojiAt ignores unknown shortcode", lines, failures);
            Check(!MarkdownPlainText.EmojiAt(":Smile:", 0, out end), "EmojiAt respects IsNameChar uppercase rejection", lines, failures);

            if (!String.IsNullOrEmpty(smile) && !String.IsNullOrEmpty(plusOne) && !String.IsNullOrEmpty(minusOne))
            {
                Check(
                    MarkdownPlainText.EmojiText("Hi :smile:!") == "Hi " + smile + "!",
                    "EmojiText replaces :smile: while preserving punctuation",
                    lines,
                    failures);
                Check(
                    MarkdownPlainText.EmojiText(":+1: and :-1:") == plusOne + " and " + minusOne,
                    "EmojiText replaces +1 and -1 shortcodes",
                    lines,
                    failures);
            }
            Check(
                MarkdownPlainText.EmojiText("Keep :unknown_code_123: intact") == "Keep :unknown_code_123: intact",
                "EmojiText keeps unknown shortcode unchanged",
                lines,
                failures);
            Check(
                MarkdownPlainText.EmojiText(":Smile: / https://example.com:8080/a:b :bad/name:") == ":Smile: / https://example.com:8080/a:b :bad/name:",
                "EmojiText respects name-character boundaries and URLs",
                lines,
                failures);

            string sampleMd =
                "Before :smile: and `:smile:` end\n" +
                "\n" +
                "```md\n" +
                ":smile: in fence\n" +
                "```\n" +
                "\n" +
                "After :rocket: text\n";

            string inlineLine = "Before :smile: and `:smile:` end";
            int outsideIdx = inlineLine.IndexOf(":smile:", StringComparison.Ordinal);
            int insideCodeIdx = inlineLine.IndexOf(":smile:", outsideIdx + 7, StringComparison.Ordinal);
            bool inCodeOutside = (bool)Call(null, typeof(MarkdownLivePreview), "IsInCodeSpan", inlineLine, outsideIdx);
            bool inCodeInside = (bool)Call(null, typeof(MarkdownLivePreview), "IsInCodeSpan", inlineLine, insideCodeIdx);
            Check(!inCodeOutside && inCodeInside, "MarkdownCodeMap IsInCodeSpan distinguishes plain text from inline code span", lines, failures);

            TextDocument doc = new TextDocument(sampleMd);
            int fenceOffset = sampleMd.IndexOf(":smile: in fence", StringComparison.Ordinal);
            int docOutsideOffset = sampleMd.IndexOf(":smile:", StringComparison.Ordinal);
            bool isCodeFence = (bool)Call(null, typeof(MarkdownLivePreview), "IsCodeAt", doc, fenceOffset);
            bool isCodePlain = (bool)Call(null, typeof(MarkdownLivePreview), "IsCodeAt", doc, docOutsideOffset);
            DocumentLine fenceDocLine = doc.GetLineByNumber(4);
            object fenceBlock = Call(null, typeof(MarkdownLivePreview), "BlockAt", doc, fenceDocLine);
            bool inFence = (bool)PropOrField(fenceBlock, "InFence");
            Check(!isCodePlain && isCodeFence && inFence, "MarkdownCodeMap IsCodeAt and BlockAt detect fenced block", lines, failures);

            MainWindow window = OpenOffscreenWindow();
            try
            {
                window.SetText(sampleMd);
                Pump();
                TextDocument editorDoc = (TextDocument)PropOrField(Field(window, typeof(MainWindow), "source"), "Document");
                object session = Field(window, typeof(MainWindow), "livePreview");
                int line1Emojis = 0;
                int line4Emojis = 0;
                int line7Emojis = 0;
                int line1FirstOffset = -1;

                object info1 = Call(session, null, "Info", editorDoc.GetLineByNumber(1));
                IList reps1 = (IList)PropOrField(info1, "Replacements");
                for (int i = 0; i < reps1.Count; i++)
                {
                    if ((bool)PropOrField(reps1[i], "Emoji"))
                    {
                        line1Emojis++;
                        line1FirstOffset = IntPropOrField(reps1[i], "StartOffset", "Start", "Offset", "Index");
                    }
                }

                object info4 = Call(session, null, "Info", editorDoc.GetLineByNumber(4));
                IList reps4 = (IList)PropOrField(info4, "Replacements");
                for (int i = 0; i < reps4.Count; i++)
                {
                    if ((bool)PropOrField(reps4[i], "Emoji"))
                    {
                        line4Emojis++;
                    }
                }

                object info7 = Call(session, null, "Info", editorDoc.GetLineByNumber(7));
                IList reps7 = (IList)PropOrField(info7, "Replacements");
                for (int i = 0; i < reps7.Count; i++)
                {
                    if ((bool)PropOrField(reps7[i], "Emoji"))
                    {
                        line7Emojis++;
                    }
                }

                Check(
                    line1Emojis == 1 && line1FirstOffset == outsideIdx && line4Emojis == 0 && line7Emojis == 1,
                    "LivePreview replaces emoji only outside inline code spans and fenced code blocks",
                    lines,
                    failures);
            }
            finally
            {
                DiscardWindow(window);
            }

            string emojiDir = Path.Combine(tempRoot, "emoji-html");
            Directory.CreateDirectory(emojiDir);
            string mdPath = Path.Combine(emojiDir, "sample.md");
            string htmlPath = Path.Combine(emojiDir, "sample.html");
            File.WriteAllText(mdPath, sampleMd, Encoding.UTF8);
            MethodInfo convertMethod = typeof(HtmlExporter).GetMethod("Convert", AnyFlags());
            Check(convertMethod != null, "HtmlExporter.Convert method found", lines, failures);
            if (convertMethod != null)
            {
                object htmlResult = convertMethod.Invoke(null, new object[] { sampleMd, mdPath, htmlPath, "ko", null, false });
                string html = htmlResult as string;
                if (String.IsNullOrEmpty(html) && File.Exists(htmlPath))
                {
                    html = File.ReadAllText(htmlPath, Encoding.UTF8);
                }
                Check(
                    !String.IsNullOrEmpty(html) &&
                    html.IndexOf("<code>:smile:</code>", StringComparison.Ordinal) >= 0 &&
                    html.IndexOf(":smile: in fence", StringComparison.Ordinal) >= 0 &&
                    (String.IsNullOrEmpty(smile) || html.IndexOf(smile, StringComparison.Ordinal) >= 0) &&
                    (String.IsNullOrEmpty(rocket) || html.IndexOf(rocket, StringComparison.Ordinal) >= 0),
                    "HtmlExporter replaces outer shortcodes and preserves :smile: inside inline code and fence",
                    lines,
                    failures);
            }
        }

        static void VerifyAppDataPaths(string tempRoot, List<string> lines, List<string> failures, List<string> findings)
        {
            string expectedLocal = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MDNote");

            Check(AppDataPaths.MarkerName == "portable-data.ini", "AppDataPaths.MarkerName is portable-data.ini", lines, failures);
            Check(
                String.Equals(AppDataPaths.LocalRoot, expectedLocal, StringComparison.OrdinalIgnoreCase),
                "AppDataPaths.LocalRoot points to %LocalAppData%\\MDNote",
                lines,
                failures);
            Check(
                !String.IsNullOrWhiteSpace(AppDataPaths.Root) && Path.IsPathRooted(AppDataPaths.Root),
                "AppDataPaths.Root is rooted and non-empty",
                lines,
                failures);

            bool derivedPortable = !String.Equals(AppDataPaths.Root, AppDataPaths.LocalRoot, StringComparison.OrdinalIgnoreCase);
            Check(
                AppDataPaths.Portable == derivedPortable,
                "AppDataPaths.Portable matches Root != LocalRoot",
                lines,
                failures);

            string expectedRoot = AppDataPaths.Portable
                ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data")
                : AppDataPaths.LocalRoot;
            Check(
                String.Equals(AppDataPaths.Root, expectedRoot, StringComparison.OrdinalIgnoreCase),
                "AppDataPaths.Root matches expected local or portable path",
                lines,
                failures);
            Check(
                String.Equals(DocumentActivation.CrashLogPath, Path.Combine(AppDataPaths.Root, "crash-log.txt"), StringComparison.OrdinalIgnoreCase),
                "DocumentActivation.CrashLogPath is placed under AppDataPaths.Root",
                lines,
                failures);

            string isolatedPrefs = Path.Combine(tempRoot, "isolated-settings.json");
            MainWindow.TestPreferencesPath = isolatedPrefs;
            string activePrefsPath = null;
            PropertyInfo prefsPathProp = typeof(MainWindow).GetProperty("PreferencesPath", AnyFlags());
            if (prefsPathProp != null)
            {
                activePrefsPath = prefsPathProp.GetValue(null, null) as string;
            }
            else
            {
                FieldInfo prefsPathField = typeof(MainWindow).GetField("PreferencesPath", AnyFlags());
                if (prefsPathField != null)
                {
                    activePrefsPath = prefsPathField.GetValue(null) as string;
                }
            }
            Check(
                String.Equals(activePrefsPath, isolatedPrefs, StringComparison.OrdinalIgnoreCase),
                "MainWindow.TestPreferencesPath overrides PreferencesPath away from real %LocalAppData%",
                lines,
                failures);

            MethodInfo resolveMethod = typeof(AppDataPaths).GetMethod("Resolve", AnyFlags());
            ParameterInfo[] resolveParams = resolveMethod != null ? resolveMethod.GetParameters() : new ParameterInfo[0];
            Check(resolveMethod != null, "AppDataPaths.Resolve method inspected", lines, failures);
            if (resolveMethod != null && resolveParams.Length == 0)
            {
                findings.Add("AppDataPaths.Resolve() has 0 parameters and hardcodes AppDomain.CurrentDomain.BaseDirectory + static cached root; temp-copy portable-data.ini toggle, read-only data folder fallback to %LocalAppData%, and CopyOldSettings cannot be unit-tested in-process without adding a parameterized overload to AppDataPaths.cs.");
            }
            lines.Add("  note: Resolve parameter count = " + resolveParams.Length.ToString(CultureInfo.InvariantCulture) + ", Portable = " + AppDataPaths.Portable.ToString());
        }

        static int IntPropOrField(object target, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                Type current = target.GetType();
                while (current != null)
                {
                    PropertyInfo prop = current.GetProperty(names[i], AnyFlags());
                    if (prop != null)
                    {
                        return Convert.ToInt32(prop.GetValue(target, null), CultureInfo.InvariantCulture);
                    }
                    FieldInfo field = current.GetField(names[i], AnyFlags());
                    if (field != null)
                    {
                        return Convert.ToInt32(field.GetValue(target), CultureInfo.InvariantCulture);
                    }
                    current = current.BaseType;
                }
            }
            return -1;
        }

        static bool ActivateTreeItemWithEnter(MainWindow window, TreeView tree, TreeViewItem item)
        {
            item.IsSelected = true;
            item.BringIntoView();
            tree.UpdateLayout();
            Pump();
            PresentationSource source = PresentationSource.FromVisual(tree);
            if (source == null)
            {
                source = PresentationSource.FromVisual(window);
            }
            if (source == null)
            {
                return false;
            }
            KeyEventArgs previewArgs = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter);
            previewArgs.RoutedEvent = UIElement.PreviewKeyDownEvent;
            tree.RaiseEvent(previewArgs);
            if (!previewArgs.Handled)
            {
                KeyEventArgs keyArgs = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter);
                keyArgs.RoutedEvent = UIElement.KeyDownEvent;
                tree.RaiseEvent(keyArgs);
            }
            Pump();
            return true;
        }

        static bool ClickTreeItemHeader(TreeView tree, TreeViewItem item, int clickCount, out bool handled)
        {
            handled = false;
            item.IsSelected = true;
            item.BringIntoView();
            tree.UpdateLayout();
            Pump();
            UIElement target = item.Header as UIElement;
            if (target == null || VisualTreeHelper.GetParent(target) == null)
            {
                return false;
            }
            MouseButtonEventArgs mouseArgs = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
            mouseArgs.RoutedEvent = Mouse.PreviewMouseDownEvent;
            typeof(MouseButtonEventArgs).GetProperty("ClickCount", AnyFlags()).SetValue(mouseArgs, clickCount, null);
            target.RaiseEvent(mouseArgs);
            handled = mouseArgs.Handled;
            Pump();
            return true;
        }

        static string DescribeReadEntries(FolderTreeReadResult read)
        {
            if (read == null || read.Entries == null)
            {
                return "<null>";
            }
            List<string> names = new List<string>();
            for (int i = 0; i < read.Entries.Count; i++)
            {
                names.Add((read.Entries[i].IsFolder ? "[D]" : "[F]") + read.Entries[i].Name);
            }
            return String.Join(", ", names.ToArray());
        }

        static string DescribeSelected(TreeView tree)
        {
            TreeViewItem selected = tree.SelectedItem as TreeViewItem;
            FolderTreeEntry entry = selected != null ? selected.Tag as FolderTreeEntry : null;
            return entry != null ? entry.Name : "<none>";
        }

        static string DescribeTreeItems(ItemCollection items)
        {
            if (items == null)
            {
                return "<null>";
            }
            List<string> parts = new List<string>();
            for (int i = 0; i < items.Count; i++)
            {
                TreeViewItem tvi = items[i] as TreeViewItem;
                FolderTreeEntry entry = tvi != null ? tvi.Tag as FolderTreeEntry : null;
                parts.Add(entry != null ? ((entry.IsFolder ? "[D]" : "[F]") + entry.Name) : (tvi != null ? Convert.ToString(tvi.Header, CultureInfo.InvariantCulture) : "<non-tvi>"));
            }
            return String.Join(", ", parts.ToArray());
        }

        static void VerifyFolderTree(string tempRoot, List<string> lines, List<string> failures, List<string> findings)
        {
            Check(FolderNameComparer.Instance.Compare("note2.md", "note10.md") < 0, "FolderNameComparer puts note2.md before note10.md", lines, failures);
            Check(FolderNameComparer.Instance.Compare("sub2", "sub10") < 0, "FolderNameComparer puts sub2 before sub10", lines, failures);
            Check(FolderNameComparer.Instance.Compare("ch1", "ch2") < 0, "FolderNameComparer puts ch1 before ch2", lines, failures);
            Check(
                FolderTree.IsShownFile("a.md") && FolderTree.IsShownFile("a.markdown") &&
                FolderTree.IsShownFile("a.txt") && !FolderTree.IsShownFile("a.png"),
                "FolderTree.IsShownFile filters markdown and txt extensions",
                lines,
                failures);

            string ftRoot = Path.Combine(tempRoot, "folder-tree");
            string sub2Dir = Path.Combine(ftRoot, "sub2");
            string sub10Dir = Path.Combine(ftRoot, "sub10");
            string hiddenDir = Path.Combine(ftRoot, ".hidden");
            string manualRoot = Path.Combine(tempRoot, "manual-root");
            string outsideDir = Path.Combine(tempRoot, "outside-dir");
            Directory.CreateDirectory(sub2Dir);
            Directory.CreateDirectory(Path.Combine(sub10Dir, "deep"));
            Directory.CreateDirectory(hiddenDir);
            Directory.CreateDirectory(manualRoot);
            Directory.CreateDirectory(outsideDir);

            string note2Path = Path.Combine(ftRoot, "note2.md");
            string note10Path = Path.Combine(ftRoot, "note10.md");
            string readmePath = Path.Combine(ftRoot, "readme.txt");
            string childPath = Path.Combine(sub2Dir, "child.md");
            string manualFilePath = Path.Combine(manualRoot, "m1.md");
            string outsideFilePath = Path.Combine(outsideDir, "outside.md");

            File.WriteAllText(note2Path, "# Note 2\n", Encoding.UTF8);
            File.WriteAllText(note10Path, "# Note 10\n", Encoding.UTF8);
            File.WriteAllText(readmePath, "plain readme\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(ftRoot, "ignore.png"), "not-png", Encoding.UTF8);
            File.WriteAllText(childPath, "# Child\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(sub10Dir, "deep", "grand.md"), "# Grand\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(hiddenDir, "secret.md"), "# Secret\n", Encoding.UTF8);
            File.SetAttributes(hiddenDir, File.GetAttributes(hiddenDir) | FileAttributes.Hidden);
            File.WriteAllText(manualFilePath, "# Manual\n", Encoding.UTF8);
            File.WriteAllText(outsideFilePath, "# Outside\n", Encoding.UTF8);

            FolderTreeReadResult read = FolderTree.ReadFolder(ftRoot);
            int actualReadCount = read != null ? read.Entries.Count : -1;
            string actualReadDesc = DescribeReadEntries(read);
            Check(
                read != null && !read.Capped && actualReadCount == 5,
                "FolderTree.ReadFolder returns 5 visible entries (excludes Hidden dir and .png) [count=" + actualReadCount.ToString(CultureInfo.InvariantCulture) + ", capped=" + (read != null && read.Capped).ToString() + ", entries=" + actualReadDesc + "]",
                lines,
                failures);
            if (read != null && read.Entries.Count == 5)
            {
                Check(
                    read.Entries[0].IsFolder && read.Entries[0].Name == "sub2" &&
                    read.Entries[1].IsFolder && read.Entries[1].Name == "sub10" &&
                    !read.Entries[2].IsFolder && read.Entries[2].Name == "note2.md" &&
                    !read.Entries[3].IsFolder && read.Entries[3].Name == "note10.md" &&
                    !read.Entries[4].IsFolder && read.Entries[4].Name == "readme.txt",
                    "FolderTree.ReadFolder sorts folders before files in natural order [entries=" + actualReadDesc + "]",
                    lines,
                    failures);
            }

            MainWindow window = OpenOffscreenWindow();
            try
            {
                Call(window, typeof(MainWindow), "SetOutlinePanel", true);
                Call(window, typeof(MainWindow), "ShowOutlineTab", true);
                Call(window, typeof(MainWindow), "SetFolderRoot", ftRoot, false);

                Border folderPanel = (Border)Field(window, typeof(MainWindow), "folderPanel");
                TreeView folderTree = (TreeView)Field(window, typeof(MainWindow), "folderTree");
                TextBlock folderName = (TextBlock)Field(window, typeof(MainWindow), "folderName");

                bool loadedRoot = PumpUntil(delegate
                {
                    if (folderTree.Items.Count != 5)
                    {
                        return false;
                    }
                    TreeViewItem first = folderTree.Items[0] as TreeViewItem;
                    return first != null && (first.Tag as FolderTreeEntry) != null;
                }, 4000);

                bool panelOpenActual = (bool)Field(window, typeof(MainWindow), "outlinePanelOpen");
                bool filesTabActual = (bool)Field(window, typeof(MainWindow), "outlineFilesTab");
                Check(
                    folderPanel.Visibility == Visibility.Visible &&
                    panelOpenActual &&
                    filesTabActual,
                    "File panel opens and activates files tab [vis=" + folderPanel.Visibility.ToString() + ", panelOpen=" + panelOpenActual.ToString() + ", filesTab=" + filesTabActual.ToString() + "]",
                    lines,
                    failures);
                string expectedDisplayName = FolderTree.DisplayName(ftRoot);
                Check(
                    loadedRoot && folderName.Text == expectedDisplayName,
                    "FolderTree loads temp directory root asynchronously [loaded=" + loadedRoot.ToString() + ", itemCount=" + folderTree.Items.Count.ToString(CultureInfo.InvariantCulture) + ", items=" + DescribeTreeItems(folderTree.Items) + ", folderName=" + folderName.Text + ", expected=" + expectedDisplayName + "]",
                    lines,
                    failures);

                if (loadedRoot)
                {
                    TreeViewItem sub2Item = (TreeViewItem)folderTree.Items[0];
                    FolderTreeEntry sub2Entry = (FolderTreeEntry)sub2Item.Tag;
                    bool hasLazyPlaceholder =
                        sub2Entry.IsFolder &&
                        !sub2Entry.Loaded &&
                        sub2Item.Items.Count == 1 &&
                        (sub2Item.Items[0] is TreeViewItem) &&
                        ((TreeViewItem)sub2Item.Items[0]).Tag == null;
                    Check(
                        hasLazyPlaceholder,
                        "Unexpanded folder holds single lazy placeholder node [isFolder=" + sub2Entry.IsFolder.ToString() + ", loaded=" + sub2Entry.Loaded.ToString() + ", childCount=" + sub2Item.Items.Count.ToString(CultureInfo.InvariantCulture) + "]",
                        lines,
                        failures);

                    sub2Item.IsExpanded = true;
                    bool expanded = PumpUntil(delegate
                    {
                        return sub2Entry.Loaded &&
                            sub2Item.Items.Count == 1 &&
                            (sub2Item.Items[0] is TreeViewItem) &&
                            (((TreeViewItem)sub2Item.Items[0]).Tag as FolderTreeEntry) != null;
                    }, 4000);
                    string expandedChildName = expanded ? ((FolderTreeEntry)((TreeViewItem)sub2Item.Items[0]).Tag).Name : "";
                    Check(
                        expanded && expandedChildName == "child.md",
                        "Expanding folder replaces placeholder with lazy-loaded child.md [expanded=" + expanded.ToString() + ", child=" + expandedChildName + ", children=" + DescribeTreeItems(sub2Item.Items) + "]",
                        lines,
                        failures);

                    TreeViewItem note2Item = (TreeViewItem)folderTree.Items[2];
                    TreeViewItem note10Item = (TreeViewItem)folderTree.Items[3];
                    int countBeforeOpen = window.OpenDocumentCount;
                    string initialPath = Convert.ToString(Field(window, typeof(MainWindow), "path"), CultureInfo.InvariantCulture);

                    bool enterRaised = ActivateTreeItemWithEnter(window, folderTree, note2Item);
                    bool note2Opened = enterRaised && PumpUntil(delegate
                    {
                        return String.Equals((string)Field(window, typeof(MainWindow), "path"), note2Path, StringComparison.OrdinalIgnoreCase);
                    }, 4000);
                    int countAfterNote2 = window.OpenDocumentCount;
                    string pathAfterNote2 = Convert.ToString(Field(window, typeof(MainWindow), "path"), CultureInfo.InvariantCulture);
                    Check(
                        note2Opened && countAfterNote2 == countBeforeOpen,
                        "Enter on folder tree opens note2.md in clean unnamed initial tab [initialPath=" + initialPath + ", countBefore=" + countBeforeOpen.ToString(CultureInfo.InvariantCulture) + ", countNow=" + countAfterNote2.ToString(CultureInfo.InvariantCulture) + ", path=" + pathAfterNote2 + "]",
                        lines,
                        failures);

                    bool clickHandled;
                    bool clickedFile = ClickTreeItemHeader(folderTree, note10Item, 1, out clickHandled);
                    bool note10Opened = clickedFile && PumpUntil(delegate
                    {
                        return window.OpenDocumentCount == countAfterNote2 + 1 &&
                            String.Equals((string)Field(window, typeof(MainWindow), "path"), note10Path, StringComparison.OrdinalIgnoreCase);
                    }, 4000);
                    Check(
                        note10Opened,
                        "Clicking note10.md opens second tab [clicked=" + clickedFile.ToString() + ", handled=" + clickHandled.ToString() + ", countBefore=" + countAfterNote2.ToString(CultureInfo.InvariantCulture) + ", countNow=" + window.OpenDocumentCount.ToString(CultureInfo.InvariantCulture) + ", path=" + Convert.ToString(Field(window, typeof(MainWindow), "path"), CultureInfo.InvariantCulture) + "]",
                        lines,
                        failures);

                    int countBeforeSwitch = window.OpenDocumentCount;
                    ActivateTreeItemWithEnter(window, folderTree, note2Item);
                    bool switchedToExisting = PumpUntil(delegate
                    {
                        return String.Equals((string)Field(window, typeof(MainWindow), "path"), note2Path, StringComparison.OrdinalIgnoreCase);
                    }, 4000);
                    Check(
                        switchedToExisting && window.OpenDocumentCount == countBeforeSwitch,
                        "Activating already-open note2.md switches to existing tab without duplicating [countBefore=" + countBeforeSwitch.ToString(CultureInfo.InvariantCulture) + ", countNow=" + window.OpenDocumentCount.ToString(CultureInfo.InvariantCulture) + ", path=" + Convert.ToString(Field(window, typeof(MainWindow), "path"), CultureInfo.InvariantCulture) + "]",
                        lines,
                        failures);

                    TreeViewItem sub10Item = (TreeViewItem)folderTree.Items[1];
                    FolderTreeEntry sub10Entry = (FolderTreeEntry)sub10Item.Tag;
                    bool sub10Unloaded = sub10Entry.IsFolder && !sub10Entry.Loaded;
                    ActivateTreeItemWithEnter(window, folderTree, sub10Item);
                    bool sub10Loaded = PumpUntil(delegate { return sub10Entry.Loaded; }, 4000);
                    Pump();
                    Check(
                        sub10Unloaded && sub10Loaded && sub10Item.IsExpanded && Object.ReferenceEquals(folderTree.SelectedItem, sub10Item),
                        "Enter on an unloaded folder keeps that folder selected after its children load [unloadedBefore=" + sub10Unloaded.ToString() + ", loaded=" + sub10Loaded.ToString() + ", expanded=" + sub10Item.IsExpanded.ToString() + ", selected=" + DescribeSelected(folderTree) + "]",
                        lines,
                        failures);
                }

                SetField(window, typeof(MainWindow), "folderManual", true);
                Call(window, typeof(MainWindow), "SetFolderRoot", manualRoot, false);
                bool manualLoaded = PumpUntil(delegate
                {
                    return String.Equals((string)Field(window, typeof(MainWindow), "folderRootPath"), manualRoot, StringComparison.OrdinalIgnoreCase) &&
                        folderTree.Items.Count == 1;
                }, 4000);
                Check(manualLoaded, "Manual root loaded into FolderTree", lines, failures);

                window.LoadFile(outsideFilePath);
                Pump();
                Call(window, typeof(MainWindow), "CycleTab", -1);
                Pump();
                Call(window, typeof(MainWindow), "CycleTab", 1);
                Pump();
                Check(
                    (bool)Field(window, typeof(MainWindow), "folderManual") &&
                    String.Equals((string)Field(window, typeof(MainWindow), "folderRootPath"), manualRoot, StringComparison.OrdinalIgnoreCase),
                    "Manual folder root is preserved across loading external file and switching tabs",
                    lines,
                    failures);

                Call(window, typeof(MainWindow), "ToggleTextModeNow");
                Pump();
                Button outlineBtn = (Button)Field(window, typeof(MainWindow), "outlineButton");
                Button outlineTabBtn = (Button)Field(window, typeof(MainWindow), "outlineTabButton");
                Button filesTabBtn = (Button)Field(window, typeof(MainWindow), "filesTabButton");
                bool txtPlainActual = (bool)PropOrFieldOrNull(window, "PlainText");
                bool txtFilesTabActual = (bool)Field(window, typeof(MainWindow), "outlineFilesTab");
                Check(
                    txtPlainActual &&
                    outlineBtn.IsEnabled &&
                    filesTabBtn.IsEnabled &&
                    outlineTabBtn.Visibility == Visibility.Collapsed &&
                    txtFilesTabActual,
                    "TXT mode keeps outline/file toggle button and files tab enabled while collapsing outline tab [PlainText=" + txtPlainActual.ToString() + ", outlineBtn.IsEnabled=" + outlineBtn.IsEnabled.ToString() + ", filesTabBtn.IsEnabled=" + filesTabBtn.IsEnabled.ToString() + ", outlineTabBtn.Visibility=" + outlineTabBtn.Visibility.ToString() + ", outlineTabBtn.IsEnabled=" + outlineTabBtn.IsEnabled.ToString() + ", outlineFilesTab=" + txtFilesTabActual.ToString() + "]",
                    lines,
                    failures);

                Call(window, typeof(MainWindow), "ToggleTextModeNow");
                Pump();
                bool mdPlainActual = (bool)PropOrFieldOrNull(window, "PlainText");
                Check(
                    !mdPlainActual &&
                    outlineBtn.IsEnabled &&
                    outlineTabBtn.Visibility == Visibility.Visible &&
                    outlineTabBtn.IsEnabled &&
                    filesTabBtn.IsEnabled,
                    "Returning to Markdown mode restores outline tab visibility and enabled state [PlainText=" + mdPlainActual.ToString() + ", outlineBtn.IsEnabled=" + outlineBtn.IsEnabled.ToString() + ", outlineTabBtn.Visibility=" + outlineTabBtn.Visibility.ToString() + ", outlineTabBtn.IsEnabled=" + outlineTabBtn.IsEnabled.ToString() + ", filesTabBtn.IsEnabled=" + filesTabBtn.IsEnabled.ToString() + "]",
                    lines,
                    failures);

                findings.Add("FolderTree.OpenFolderPicker calls native COM FolderPicker.Pick directly with no test hook; manual root retention was verified by setting folderManual + SetFolderRoot rather than invoking the native picker dialog.");
            }
            finally
            {
                DiscardWindow(window);
            }
        }

        static void VerifySidebarSearch(string tempRoot, List<string> lines, List<string> failures, List<string> findings)
        {
            string ssRoot = Path.Combine(tempRoot, "sidebar-search");
            string otherRoot = Path.Combine(tempRoot, "sidebar-search-other");
            string noMatchRoot = Path.Combine(tempRoot, "sidebar-search-nomatch");
            string d3Dir = Path.Combine(ssRoot, "d1", "d2", "d3");
            string hiddenDir = Path.Combine(ssRoot, ".hid");
            Directory.CreateDirectory(d3Dir);
            Directory.CreateDirectory(hiddenDir);
            Directory.CreateDirectory(otherRoot);
            Directory.CreateDirectory(noMatchRoot);
            File.WriteAllText(Path.Combine(ssRoot, "alpha-note.md"), "# n\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(ssRoot, "Alpha.txt"), "t\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(ssRoot, "beta.md"), "alpha alpha alpha\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(ssRoot, "alpha.png"), "png", Encoding.UTF8);
            File.WriteAllText(Path.Combine(ssRoot, "d1", "alpha-d1.md"), "# d1\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(ssRoot, "d1", "d2", "alpha-d2.md"), "# d2\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(d3Dir, "alpha-d3.md"), "# d3\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(hiddenDir, "alpha-hidden.md"), "# h\n", Encoding.UTF8);
            File.SetAttributes(hiddenDir, File.GetAttributes(hiddenDir) | FileAttributes.Hidden);
            File.WriteAllText(Path.Combine(otherRoot, "alpha-other.md"), "# o\n", Encoding.UTF8);
            for (int i = 1; i <= 6; i++)
            {
                File.WriteAllText(Path.Combine(noMatchRoot, "n" + i.ToString(CultureInfo.InvariantCulture) + ".png"), "x", Encoding.UTF8);
            }

            VerifyFolderSearchScanner(ssRoot, noMatchRoot, lines, failures);
            VerifyFolderSearchWindow(ssRoot, otherRoot, lines, failures);
            VerifySidebarSearchFixes(tempRoot, ssRoot, lines, failures);

            string smallSignature = VerifyOutlineSearch("small", false, lines, failures);
            string largeSignature = VerifyOutlineSearch("large", true, lines, failures);
            Check(
                smallSignature.Length > 0 && smallSignature == largeSignature,
                "Outline search yields identical filtered hierarchy for small and large documents [small=" + smallSignature + ", large=" + largeSignature + "]",
                lines,
                failures);
            findings.Add("Sidebar search probes never create thousands of files: caps are exercised through FolderTree.Search overloads and the folderSearchResultStep/folderSearchVisitStep instance fields; the absolute ceilings (20,000 results / 100,000 visited) are only checked as constants.");
        }

        static void VerifySidebarSearchFixes(string tempRoot, string ssRoot, List<string> lines, List<string> failures)
        {
            ShortcutGesture altL;
            ShortcutGesture ctrlL;
            bool altCreated = ShortcutGesture.TryCreate(ModifierKeys.Alt, Key.L, out altL);
            bool ctrlCreated = ShortcutGesture.TryCreate(ModifierKeys.Control, Key.L, out ctrlL);
            Check(
                altCreated && ctrlCreated && !altL.IsAssignable && ctrlL.IsAssignable,
                "Alt+L stays reserved for the search bar's selection toggle while Ctrl+L remains assignable",
                lines,
                failures);

            string cacheRoot = Path.Combine(tempRoot, "sidebar-cache");
            Directory.CreateDirectory(cacheRoot);
            string knownFile = Path.Combine(cacheRoot, "a.md");
            File.WriteAllText(knownFile, "x", Encoding.UTF8);
            FolderTree.ClearSearchCache();
            FolderSearchResult healthy = FolderTree.Search(cacheRoot, "a", 100, 1000, FolderTree.FolderSearchMaxDepth, CancellationToken.None);
            Check(!healthy.Incomplete && healthy.Hits.Count == 1, "A healthy folder scan is not flagged incomplete", lines, failures);
            Check(
                !FolderTree.InvalidateSearchCacheForNewFile(Path.Combine(cacheRoot, "c.png")) &&
                !FolderTree.InvalidateSearchCacheForNewFile(knownFile) &&
                !FolderTree.InvalidateSearchCacheForNewFile(Path.Combine(tempRoot, "sidebar-cache-sibling", "z.md")),
                "A new-file notice keeps the search cache for hidden types, already indexed files and paths outside the cached root",
                lines,
                failures);
            string addedFile = Path.Combine(cacheRoot, "b.md");
            bool dropped = FolderTree.InvalidateSearchCacheForNewFile(addedFile);
            bool nothingCached = FolderTree.InvalidateSearchCacheForNewFile(addedFile);
            Check(dropped && nothingCached, "A new shown file under the cached root drops the cache and still bumps the generation when no cache exists", lines, failures);
            Check(
                FolderTree.ShouldSkipReparseDirectory(0u) &&
                FolderTree.ShouldSkipReparseDirectory(0xA0000003u) &&
                FolderTree.ShouldSkipReparseDirectory(0xA000000Cu) &&
                !FolderTree.ShouldSkipReparseDirectory(0x9000001Au),
                "Folder search skips symlink/junction reparse tags while allowing cloud placeholder reparse tags",
                lines,
                failures);

            FolderTree.ClearSearchCache();
            CancellationTokenSource canceled = new CancellationTokenSource();
            canceled.Cancel();
            FolderSearchResult cancelledScan = FolderTree.Search(cacheRoot, "a", 100, 1000, FolderTree.FolderSearchMaxDepth, canceled.Token);
            Check(
                cancelledScan.Canceled && FolderTree.InvalidateSearchCacheForNewFile(knownFile),
                "A scan cancelled before reading any directory never publishes a cache",
                lines,
                failures);
            FolderSearchResult missing = FolderTree.Search(Path.Combine(tempRoot, "sidebar-cache-missing"), "a", 100, 1000, FolderTree.FolderSearchMaxDepth, CancellationToken.None);
            Check(missing.Incomplete, "An unreadable search root marks the result incomplete instead of empty", lines, failures);
            FolderTree.ClearSearchCache();

            MainWindow window = OpenOffscreenWindow();
            try
            {
                Type type = typeof(MainWindow);
                SetField(window, type, "folderManual", true);
                Call(window, type, "SetOutlinePanel", true);
                Call(window, type, "ShowOutlineTab", true);
                Call(window, type, "SetFolderRoot", ssRoot, false);
                TreeView folderTree = (TreeView)Field(window, type, "folderTree");
                PumpUntil(delegate
                {
                    return String.Equals((string)Field(window, type, "folderRootPath"), ssRoot, StringComparison.OrdinalIgnoreCase) && folderTree.Items.Count == 4;
                }, 4000);
                Call(window, type, "SetSidebarSearchOpen", true);
                TextBox box = (TextBox)Field(window, type, "sidebarSearchBox");
                Button searchButton = (Button)Field(window, type, "sidebarSearchButton");
                Check(
                    ((Dictionary<FrameworkElement, string>)Field(window, type, "shortcutTipIds")).ContainsKey(searchButton) && ((string)searchButton.ToolTip).StartsWith("사이드바 검색", StringComparison.Ordinal),
                    "The sidebar search toggle shows its shortcut tooltip",
                    lines,
                    failures);

                box.Text = "alpha";
                bool first = WaitFolderSearch(window, "alpha", delegate(FolderSearchResult r) { return r.Hits.Count > 0; });
                ListBox list = (ListBox)Field(window, type, "folderSearchList");
                Grid host = (Grid)Field(window, type, "folderSearchHost");
                string pathBefore = (string)Field(window, type, "path");
                box.Text = "alph";
                Call(window, type, "OpenFirstFolderSearchHit");
                Call(window, type, "FocusFolderSearchList");
                Check(
                    first && Call(window, type, "CurrentFolderSearchResult") == null && list.Items.Count > 0 && (string)Field(window, type, "path") == pathBefore &&
                    (string)Field(window, type, "folderSearchStatus") == "" && !list.IsKeyboardFocusWithin,
                    "While the debounce is pending the previous rows stay but Enter, Down and the count ignore the stale result",
                    lines,
                    failures);
                bool fresh = WaitFolderSearch(window, "alph", delegate(FolderSearchResult r) { return r.Hits.Count > 0; });
                string otherCacheDir = Path.Combine(tempRoot, "sidebar-other-window-cache");
                Directory.CreateDirectory(otherCacheDir);
                File.WriteAllText(Path.Combine(otherCacheDir, "other.md"), "# other\n", new UTF8Encoding(false));
                FolderTree.Search(otherCacheDir, "other", 100, 1000, FolderTree.FolderSearchMaxDepth, CancellationToken.None);
                string newInFirst = Path.Combine(ssRoot, "alph-dual-window.md");
                File.WriteAllText(newInFirst, "# new\n", new UTF8Encoding(false));
                Call(window, type, "RefreshFolderSearchAfterNewFile", newInFirst);
                bool dualRefreshed = WaitFolderSearch(window, "alph", delegate(FolderSearchResult r)
                {
                    foreach (FolderSearchHit h in r.Hits) if (String.Equals(h.Name, "alph-dual-window.md", StringComparison.OrdinalIgnoreCase)) return true;
                    return false;
                });
                Check(
                    fresh && dualRefreshed,
                    "A new file saved into another window's searched root refreshes that window even when the shared cache holds a different root",
                    lines,
                    failures);
                Call(window, type, "FocusFolderSearchList");
                Check(fresh && Call(window, type, "CurrentFolderSearchResult") != null && list.SelectedIndex == 0, "A current result accepts Down and selects the first row", lines, failures);

                SetField(window, type, "readingImmersion", true);
                Call(window, type, "SyncFolderSearch");
                Check(
                    !(bool)Call(window, type, "FolderSearchWanted") && Field(window, type, "folderSearchResult") == null && host.Visibility == Visibility.Collapsed,
                    "Reading immersion cancels and hides the folder search",
                    lines,
                    failures);
                SetField(window, type, "readingImmersion", false);
                Call(window, type, "SyncFolderSearch");
                bool resumed = WaitFolderSearch(window, "alph", delegate(FolderSearchResult r) { return r.Hits.Count > 0; });
                Check(resumed && host.Visibility == Visibility.Visible, "Leaving reading immersion restarts the folder search", lines, failures);

                ((UIElement)Field(window, type, "source")).Focus();
                Pump();
                Check(!(bool)Call(window, type, "SidebarSearchOwnsEscape"), "Esc is not claimed by the sidebar search while it has no keyboard focus", lines, failures);

                Call(window, type, "ShowOutlineTab", true);
                string previousLanguage = (string)Field(window, type, "language");
                SetField(window, type, "language", "en");
                Call(window, type, "ApplyLanguage");
                TextBlock hint = (TextBlock)Field(window, type, "sidebarSearchHint");
                TextBlock empty = (TextBlock)Field(window, type, "folderSearchEmpty");
                Button more = (Button)Field(window, type, "folderSearchMoreButton");
                Check(
                    hint.Text == "Search file names" && empty.Text == "No matching items" && Object.Equals(more.Content, "Load more"),
                    "Switching language re-translates the search placeholder, empty caption and More button [hint=" + hint.Text + ", empty=" + empty.Text + ", more=" + Convert.ToString(more.Content, CultureInfo.InvariantCulture) + "]",
                    lines,
                    failures);
                SetField(window, type, "language", previousLanguage);
                Call(window, type, "ApplyLanguage");

                // A1: clearing query then closing search still invalidates cache so external new file appears
                box.Text = "";
                Call(window, type, "CloseSidebarSearch");
                string postCloseFile = Path.Combine(ssRoot, "alph-after-clear-close.md");
                File.WriteAllText(postCloseFile, "# post close\n", new UTF8Encoding(false));
                Call(window, type, "SetSidebarSearchOpen", true);
                box.Text = "alph-after-clear";
                bool foundAfterClearClose = WaitFolderSearch(window, "alph-after-clear", delegate(FolderSearchResult r)
                {
                    foreach (FolderSearchHit h in r.Hits) if (String.Equals(h.Name, "alph-after-clear-close.md", StringComparison.OrdinalIgnoreCase)) return true;
                    return false;
                });
                Check(foundAfterClearClose, "Clearing folder search query then closing still invalidates the shared cache", lines, failures);

                // A4: closed search ignores late TextChanged; Korean ImeProcessed(Escape) closes while Enter/Down do not
                Call(window, type, "CloseSidebarSearch");
                box.Text = "late-ime-commit";
                Check(
                    (string)Field(window, type, "folderSearchQuery") == "",
                    "TextChanged after closing sidebar search does not resurrect the cleared query",
                    lines,
                    failures);
                Call(window, type, "SetSidebarSearchOpen", true);
                Func<bool> prevKorean = MainWindow.FindEscapeKoreanProbe;
                try
                {
                    PresentationSource src = PresentationSource.FromVisual(box);
                    if (src != null)
                    {
                        MainWindow.FindEscapeKoreanProbe = delegate { return true; };
                        var imeEnter = new KeyEventArgs(Keyboard.PrimaryDevice, src, 0, Key.ImeProcessed) { RoutedEvent = UIElement.PreviewKeyDownEvent };
                        typeof(KeyEventArgs).GetField("_realKey", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(imeEnter, Key.Enter);
                        box.RaiseEvent(imeEnter);
                        var imeDown = new KeyEventArgs(Keyboard.PrimaryDevice, src, 0, Key.ImeProcessed) { RoutedEvent = UIElement.PreviewKeyDownEvent };
                        typeof(KeyEventArgs).GetField("_realKey", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(imeDown, Key.Down);
                        box.RaiseEvent(imeDown);
                        bool enterDownUnhandled = !imeEnter.Handled && !imeDown.Handled && (bool)Field(window, type, "folderSearchOpen");
                        MainWindow.FindEscapeKoreanProbe = delegate { return false; };
                        var nonKoEsc = new KeyEventArgs(Keyboard.PrimaryDevice, src, 0, Key.ImeProcessed) { RoutedEvent = UIElement.PreviewKeyDownEvent };
                        typeof(KeyEventArgs).GetField("_realKey", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(nonKoEsc, Key.Escape);
                        box.RaiseEvent(nonKoEsc);
                        bool nonKoKept = !nonKoEsc.Handled && (bool)Field(window, type, "folderSearchOpen");
                        MainWindow.FindEscapeKoreanProbe = delegate { return true; };
                        var koEsc = new KeyEventArgs(Keyboard.PrimaryDevice, src, 0, Key.ImeProcessed) { RoutedEvent = UIElement.PreviewKeyDownEvent };
                        typeof(KeyEventArgs).GetField("_realKey", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(koEsc, Key.Escape);
                        box.RaiseEvent(koEsc);
                        bool koClosed = koEsc.Handled && !(bool)Field(window, type, "folderSearchOpen");
                        Check(
                            enterDownUnhandled && nonKoKept && koClosed,
                            "Sidebar search Korean IME handles ImeProcessed(Escape) only and leaves Enter/Down and non-Korean Escape to IME [ed=" + enterDownUnhandled + ", nonKo=" + nonKoKept + ", ko=" + koClosed + "]",
                            lines,
                            failures);
                    }
                }
                finally
                {
                    MainWindow.FindEscapeKoreanProbe = prevKorean;
                }
            }
            finally
            {
                DiscardWindow(window);
            }
        }

        static string NameSet(FolderSearchResult result)
        {
            List<string> names = new List<string>();
            for (int i = 0; i < result.Hits.Count; i++)
            {
                names.Add(result.Hits[i].Name);
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return String.Join("|", names.ToArray());
        }

        static void VerifyFolderSearchScanner(string ssRoot, string noMatchRoot, List<string> lines, List<string> failures)
        {
            Check(
                FolderTree.FolderSearchResultStep == 2000 && FolderTree.FolderSearchVisitStep == 10000 && FolderTree.FolderSearchMaxDepth == 12 &&
                FolderTree.FolderSearchResultCeiling == 20000 && FolderTree.FolderSearchVisitCeiling == 100000,
                "Folder search step caps are 2000 results / 10000 visited / depth 12 with 20000 / 100000 ceilings",
                lines,
                failures);

            CancellationToken none = CancellationToken.None;
            FolderSearchResult full = FolderTree.Search(ssRoot, "alpha", 100, 1000, 12, none);
            string[] expected = new string[] { "alpha-d1.md", "alpha-d2.md", "alpha-d3.md", "alpha-note.md", "Alpha.txt" };
            Check(
                full.Hits.Count == 5 && NameSet(full) == String.Join("|", expected) && !full.ResultCapped && !full.VisitCapped && !full.DepthLimited,
                "Folder search matches only IsShownFile names (not .png, hidden folders or file contents) [names=" + NameSet(full) + "]",
                lines,
                failures);
            Check(
                full.Visited == 11,
                "Folder search counts every visited entry before filtering [visited=" + full.Visited.ToString(CultureInfo.InvariantCulture) + "]",
                lines,
                failures);

            FolderSearchResult depthOne = FolderTree.Search(ssRoot, "alpha", 100, 1000, 1, none);
            Check(
                depthOne.Hits.Count == 3 && depthOne.DepthLimited && NameSet(depthOne).IndexOf("alpha-d2.md", StringComparison.Ordinal) < 0,
                "Folder search stops descending below the depth cap [hits=" + NameSet(depthOne) + ", depthLimited=" + depthOne.DepthLimited.ToString() + "]",
                lines,
                failures);

            FolderSearchResult visitCapped = FolderTree.Search(noMatchRoot, "zzz", 100, 3, 12, none);
            Check(
                visitCapped.VisitCapped && visitCapped.Visited == 3 && visitCapped.Hits.Count == 0,
                "Folder search visited cap counts non-matching entries [visited=" + visitCapped.Visited.ToString(CultureInfo.InvariantCulture) + ", capped=" + visitCapped.VisitCapped.ToString() + "]",
                lines,
                failures);
            FolderSearchResult visitExact = FolderTree.Search(noMatchRoot, "zzz", 100, 6, 12, none);
            Check(
                !visitExact.VisitCapped && visitExact.Visited == 6,
                "Folder search does not report a visited cap when every entry fits [visited=" + visitExact.Visited.ToString(CultureInfo.InvariantCulture) + "]",
                lines,
                failures);

            FolderSearchResult resultCapped = FolderTree.Search(ssRoot, "alpha", 2, 1000, 12, none);
            FolderSearchResult resultExact = FolderTree.Search(ssRoot, "alpha", 5, 1000, 12, none);
            Check(
                resultCapped.ResultCapped && resultCapped.Hits.Count == 2 && !resultExact.ResultCapped && resultExact.Hits.Count == 5,
                "Folder search result cap triggers only when more matches remain [capped=" + resultCapped.Hits.Count.ToString(CultureInfo.InvariantCulture) + ", exact=" + resultExact.Hits.Count.ToString(CultureInfo.InvariantCulture) + "]",
                lines,
                failures);

            CancellationTokenSource cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            FolderSearchResult canceledResult = FolderTree.Search(ssRoot, "alpha", 100, 1000, 12, cancelled.Token);
            Check(canceledResult.Canceled && canceledResult.Hits.Count == 0, "Folder search honors a cancelled token", lines, failures);

            FolderTree.SearchGate.Wait();
            try
            {
                CancellationTokenSource waiting = new CancellationTokenSource();
                System.Threading.Tasks.Task<FolderSearchResult> queued = FolderTree.SearchAsync(ssRoot, "alpha", 100, 1000, 12, waiting.Token);
                bool blocked = !queued.IsCompleted;
                waiting.Cancel();
                bool abandoned = PumpUntil(delegate { return queued.IsCompleted; }, 2000);
                Check(
                    blocked && abandoned && queued.IsCanceled,
                    "Folder search gate keeps a second scan queued and drops it when cancelled [blocked=" + blocked.ToString() + ", completed=" + abandoned.ToString() + ", canceled=" + queued.IsCanceled.ToString() + "]",
                    lines,
                    failures);
            }
            finally
            {
                FolderTree.SearchGate.Release();
            }
            Check(FolderTree.SearchGate.CurrentCount == 1, "Folder search gate is released after a cancelled waiter", lines, failures);
        }

        static void RaiseKey(UIElement target, Key key)
        {
            PresentationSource presentation = PresentationSource.FromVisual(target);
            KeyEventArgs args = new KeyEventArgs(Keyboard.PrimaryDevice, presentation, 0, key);
            args.RoutedEvent = UIElement.PreviewKeyDownEvent;
            target.RaiseEvent(args);
            Pump();
        }

        static T FindDescendant<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null)
            {
                return null;
            }
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                T match = child as T;
                if (match != null)
                {
                    return match;
                }
                T nested = FindDescendant<T>(child);
                if (nested != null)
                {
                    return nested;
                }
            }
            return null;
        }

        static bool WaitFolderSearch(MainWindow window, string query, Func<FolderSearchResult, bool> accept)
        {
            return PumpUntil(delegate
            {
                FolderSearchResult result = (FolderSearchResult)Field(window, typeof(MainWindow), "folderSearchResult");
                return result != null && result.Query == query && accept(result);
            }, 5000);
        }

        static void VerifyFolderSearchWindow(string ssRoot, string otherRoot, List<string> lines, List<string> failures)
        {
            MainWindow window = OpenOffscreenWindow();
            try
            {
                Type type = typeof(MainWindow);
                SetField(window, type, "folderManual", true);
                SetField(window, type, "folderSearchResultStep", 2);
                Call(window, type, "ResetFolderSearchLimits");
                Call(window, type, "SetOutlinePanel", true);
                Call(window, type, "ShowOutlineTab", true);
                Call(window, type, "SetFolderRoot", ssRoot, false);
                TreeView folderTree = (TreeView)Field(window, type, "folderTree");
                bool rootLoaded = PumpUntil(delegate
                {
                    return String.Equals((string)Field(window, type, "folderRootPath"), ssRoot, StringComparison.OrdinalIgnoreCase) &&
                        folderTree.Items.Count == 4 && (folderTree.Items[0] as TreeViewItem) != null && ((TreeViewItem)folderTree.Items[0]).Tag is FolderTreeEntry;
                }, 4000);
                Check(rootLoaded, "Sidebar search fixture root loaded into the file tree [items=" + folderTree.Items.Count.ToString(CultureInfo.InvariantCulture) + "]", lines, failures);

                Call(window, type, "SetSidebarSearchOpen", true);
                TextBox box = (TextBox)Field(window, type, "sidebarSearchBox");
                Button searchButton = (Button)Field(window, type, "sidebarSearchButton");
                Check(
                    (bool)Field(window, type, "folderSearchOpen") && !(bool)Field(window, type, "outlineSearchOpen") && Object.Equals(searchButton.Tag, "Active"),
                    "Opening search on the files tab leaves the outline tab search closed and marks the toggle active",
                    lines,
                    failures);

                box.Text = "alpha";
                bool capped = WaitFolderSearch(window, "alpha", delegate(FolderSearchResult r) { return r.Hits.Count == 2 && r.ResultCapped; });
                ListBox list = (ListBox)Field(window, type, "folderSearchList");
                Grid host = (Grid)Field(window, type, "folderSearchHost");
                list.UpdateLayout();
                Pump();
                Check(
                    capped && host.Visibility == Visibility.Visible && list.Items.Count == 2,
                    "Debounced file name search publishes the first capped page into the result list [capped=" + capped.ToString() + ", items=" + list.Items.Count.ToString(CultureInfo.InvariantCulture) + "]",
                    lines,
                    failures);
                Check(
                    VirtualizingStackPanel.GetIsVirtualizing(list) && VirtualizingStackPanel.GetVirtualizationMode(list) == VirtualizationMode.Recycling &&
                    FindDescendant<VirtualizingStackPanel>(list) != null,
                    "File search results use a recycling virtualized ListBox",
                    lines,
                    failures);

                Border notice = (Border)Field(window, type, "folderSearchNotice");
                Button more = (Button)Field(window, type, "folderSearchMoreButton");
                Check(
                    notice.Visibility == Visibility.Visible && more.Visibility == Visibility.Visible && more.IsEnabled && Object.Equals(more.Content, "더보기") &&
                    (string)Field(window, type, "folderSearchStatus") == "2건",
                    "Capped file search shows the notice, the 더보기 button and the count [content=" + Convert.ToString(more.Content, CultureInfo.InvariantCulture) + ", status=" + (string)Field(window, type, "folderSearchStatus") + "]",
                    lines,
                    failures);
                Check(list.ContextMenu != null && list.ContextMenu.Items.Count == 2 && folderTree.ContextMenu != null, "File search results keep a reveal/copy-path context menu next to the tree menu", lines, failures);

                more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                bool secondPage = WaitFolderSearch(window, "alpha", delegate(FolderSearchResult r) { return r.ResultLimit == 4 && r.Hits.Count == 4 && r.ResultCapped; });
                Check(secondPage, "더보기 raises the result limit by one step and re-runs the same query", lines, failures);
                more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                bool lastPage = WaitFolderSearch(window, "alpha", delegate(FolderSearchResult r) { return r.ResultLimit == 6 && r.Hits.Count == 5 && !r.ResultCapped; });
                Check(
                    lastPage && notice.Visibility == Visibility.Collapsed && (string)Field(window, type, "folderSearchStatus") == "5건",
                    "더보기 reaches the full result set and hides the cap notice",
                    lines,
                    failures);

                Call(window, type, "ShowOutlineTab", false);
                Border slot = (Border)Field(window, type, "sidebarSearchSlot");
                Check(
                    Field(window, type, "folderSearchResult") == null && host.Visibility == Visibility.Collapsed &&
                    (string)Field(window, type, "folderSearchQuery") == "alpha" && !(bool)Field(window, type, "outlineSearchOpen") &&
                    slot.Visibility == Visibility.Collapsed,
                    "Switching to the outline tab invalidates file search but keeps its query and shows the outline tab's own empty search state",
                    lines,
                    failures);
                Call(window, type, "SetSidebarSearchOpen", true);
                box.Text = "zz";
                Check(
                    (string)Field(window, type, "outlineSearchQuery") == "zz" && (string)Field(window, type, "folderSearchQuery") == "alpha" && (bool)Field(window, type, "folderSearchOpen"),
                    "Outline and file searches keep separate query and open state",
                    lines,
                    failures);
                Call(window, type, "ShowOutlineTab", true);
                bool restored = WaitFolderSearch(window, "alpha", delegate(FolderSearchResult r) { return r.Hits.Count == 2; });
                Check(
                    restored && box.Text == "alpha" && (string)Field(window, type, "outlineSearchQuery") == "zz",
                    "Returning to the files tab restores its query in the shared slot and re-runs the search [restored=" + restored.ToString() + ", text=" + box.Text + "]",
                    lines,
                    failures);

                int generationBefore = (int)Field(window, type, "folderSearchGeneration");
                Call(window, type, "SetFolderRoot", otherRoot, false);
                bool otherRootHits = WaitFolderSearch(window, "alpha", delegate(FolderSearchResult r)
                {
                    return String.Equals(r.Root, otherRoot, StringComparison.OrdinalIgnoreCase) && r.Hits.Count == 1 && r.Hits[0].Name == "alpha-other.md";
                });
                Check(
                    otherRootHits && (int)Field(window, type, "folderSearchGeneration") > generationBefore,
                    "Changing the folder root invalidates the old search generation and searches the new root",
                    lines,
                    failures);

                Call(window, type, "InvalidateFolderSearch");
                Call(window, type, "StartFolderSearch");
                bool running = (bool)Field(window, type, "folderSearchRunning");
                Call(window, type, "CancelFolderSearchRun");
                PumpUntil(delegate { return false; }, 600);
                Check(
                    running && Field(window, type, "folderSearchResult") == null && !(bool)Field(window, type, "folderSearchRunning"),
                    "A search cancelled before it finishes never publishes a stale result [running=" + running.ToString() + "]",
                    lines,
                    failures);

                RaiseKey(box, Key.Escape);
                Check(
                    !(bool)Field(window, type, "folderSearchOpen") && (string)Field(window, type, "folderSearchQuery") == "" &&
                    host.Visibility == Visibility.Collapsed && Field(window, type, "folderSearchResult") == null && slot.Visibility == Visibility.Collapsed,
                    "Esc in the search box clears the query and closes that tab's search",
                    lines,
                    failures);

                Call(window, type, "SetSidebarSearchOpen", true);
                Call(window, type, "ToggleTextModeNow");
                Pump();
                Button outlineTabButton = (Button)Field(window, type, "outlineTabButton");
                Check(
                    (bool)Field(window, type, "outlineFilesTab") && outlineTabButton.Visibility == Visibility.Collapsed &&
                    searchButton.Visibility == Visibility.Visible && searchButton.IsEnabled && (bool)Field(window, type, "folderSearchOpen"),
                    "TXT mode still forces the files tab while the search toggle stays available",
                    lines,
                    failures);
                Call(window, type, "ToggleTextModeNow");
                Pump();
                Check(outlineTabButton.Visibility == Visibility.Visible, "Leaving TXT mode restores the outline tab next to the search toggle", lines, failures);
            }
            finally
            {
                DiscardWindow(window);
            }
        }

        static bool FoldFirstOutlineRoot(TreeView outline)
        {
            if (outline.Items.Count == 0)
            {
                return false;
            }
            object first = outline.Items[0];
            TreeViewItem item = first as TreeViewItem;
            if (item != null)
            {
                item.IsExpanded = false;
                return true;
            }
            PropertyInfo expanded = first.GetType().GetProperty("Expanded", AnyFlags());
            if (expanded == null)
            {
                return false;
            }
            expanded.SetValue(first, false, null);
            return true;
        }

        static void AppendFilterSignature(List<MainWindow.OutlineFilterRow> rows, StringBuilder builder)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                builder.Append(rows[i].Matched ? "*" : "").Append(rows[i].Title).Append('[');
                AppendFilterSignature(rows[i].Children, builder);
                builder.Append(']');
            }
        }

        static string VerifyOutlineSearch(string label, bool large, List<string> lines, List<string> failures)
        {
            StringBuilder text = new StringBuilder("# Guide\n\n## Alpha Setup\n\n### Deep alpha detail\n\n## Beta\n\n");
            if (large)
            {
                for (int i = 0; i < 2100; i++)
                {
                    text.Append("body line\n");
                }
            }
            string signature = "";
            MainWindow window = OpenOffscreenWindow();
            try
            {
                Type type = typeof(MainWindow);
                window.SetText(text.ToString());
                Call(window, type, "SetOutlinePanel", true);
                Call(window, type, "ShowOutlineTab", false);
                Call(window, type, "RefreshOutline");
                SourceEditor source = (SourceEditor)Field(window, type, "source");
                bool published = PumpUntil(delegate
                {
                    return Field(window, type, "publishedOutlineNodes") != null && Object.ReferenceEquals(Field(window, type, "publishedOutlineDocument"), source.Document);
                }, 6000);
                Check(published, "Outline model is published for the " + label + " document", lines, failures);
                if (!published)
                {
                    return signature;
                }

                TreeView outline = (TreeView)Field(window, type, "outline");
                bool folded = FoldFirstOutlineRoot(outline);
                int foldedBefore = ((MainWindow.OutlineState)Call(window, type, "CaptureOutlineState")).Folded.Count;
                Check(folded && foldedBefore == 1, "[" + label + "] outline fold state captured before searching [folded=" + foldedBefore.ToString(CultureInfo.InvariantCulture) + "]", lines, failures);

                Call(window, type, "SetSidebarSearchOpen", true);
                TextBox box = (TextBox)Field(window, type, "sidebarSearchBox");
                box.Text = "alpha";
                Pump();
                List<MainWindow.OutlineFilterRow> rows = (List<MainWindow.OutlineFilterRow>)Field(window, type, "outlineFilterRows");
                StringBuilder shape = new StringBuilder();
                if (rows != null)
                {
                    AppendFilterSignature(rows, shape);
                }
                signature = shape.ToString();
                Check(
                    signature == "Guide[*Alpha Setup[*Deep alpha detail[]]]" && (string)Field(window, type, "outlineSearchStatus") == "2건",
                    "[" + label + "] outline search keeps the ancestor chain and counts matches [shape=" + signature + "]",
                    lines,
                    failures);

                Grid filterHost = (Grid)Field(window, type, "outlineFilterHost");
                Check(
                    filterHost.Visibility == Visibility.Visible && !outline.IsEnabled && Field(window, type, "outlineFilterTree") != null,
                    "[" + label + "] filtered rows are shown in the overlay while the real outline stays untouched",
                    lines,
                    failures);

                MarkdownLivePreview.TocData toc = Field(window, type, "tocData") as MarkdownLivePreview.TocData;
                Check(
                    toc != null && toc.Entries.Length == 4,
                    "[" + label + "] [TOC] still receives the full unfiltered heading list [entries=" + (toc == null ? -1 : toc.Entries.Length).ToString(CultureInfo.InvariantCulture) + "]",
                    lines,
                    failures);
                Check(
                    ((MainWindow.OutlineState)Call(window, type, "CaptureOutlineState")).Folded.Count == foldedBefore,
                    "[" + label + "] filtering does not rewrite the saved outline expansion state",
                    lines,
                    failures);

                Call(window, type, "JumpFirstOutlineMatch");
                int headingLineOffset = source.Document.Text.IndexOf("## Alpha Setup", StringComparison.Ordinal);
                int headingTextOffset = source.Document.Text.IndexOf("Alpha Setup", StringComparison.Ordinal);
                Check(
                    source.CaretIndex == headingLineOffset || source.CaretIndex == headingTextOffset,
                    "[" + label + "] Enter jumps to the first matching heading [caret=" + source.CaretIndex.ToString(CultureInfo.InvariantCulture) + ", expected=" + headingLineOffset.ToString(CultureInfo.InvariantCulture) + " or " + headingTextOffset.ToString(CultureInfo.InvariantCulture) + "]",
                    lines,
                    failures);

                box.Text = "zzzz";
                Pump();
                TextBlock empty = (TextBlock)Field(window, type, "outlineFilterEmpty");
                Check(
                    empty.Visibility == Visibility.Visible && (string)Field(window, type, "outlineSearchStatus") == "0건",
                    "[" + label + "] outline search shows the empty state for zero matches",
                    lines,
                    failures);

                box.Text = "";
                Pump();
                Check(
                    filterHost.Visibility == Visibility.Collapsed && outline.IsEnabled && (bool)Field(window, type, "outlineSearchOpen") &&
                    ((MainWindow.OutlineState)Call(window, type, "CaptureOutlineState")).Folded.Count == foldedBefore,
                    "[" + label + "] clearing the query restores the full outline with its real expansion state",
                    lines,
                    failures);

                box.Text = "alpha";
                Pump();
                RaiseKey(box, Key.Escape);
                Check(
                    !(bool)Field(window, type, "outlineSearchOpen") && (string)Field(window, type, "outlineSearchQuery") == "" && filterHost.Visibility == Visibility.Collapsed && outline.IsEnabled,
                    "[" + label + "] Esc closes the outline search and clears its query",
                    lines,
                    failures);
            }
            finally
            {
                DiscardWindow(window);
            }
            return signature;
        }

        static void VerifyDocumentActivation(string tempRoot, List<string> lines, List<string> failures)
        {
            string actDir = Path.Combine(tempRoot, "activation");
            Directory.CreateDirectory(actDir);
            string deferred1 = Path.Combine(actDir, "deferred1.md");
            string deferred2 = Path.Combine(actDir, "deferred2.md");
            string immediate = Path.Combine(actDir, "immediate.md");
            File.WriteAllText(deferred1, "# Deferred 1\n", Encoding.UTF8);
            File.WriteAllText(deferred2, "# Deferred 2\n", Encoding.UTF8);
            File.WriteAllText(immediate, "# Immediate\n", Encoding.UTF8);

            MainWindow window = OpenOffscreenWindow();
            try
            {
                DocumentActivation.ActiveWindow = window;
                Application appInit = Application.Current;
                int initDepth = window.DocumentDialogDepth;
                bool initOpen = window.IsDocumentDialogOpen;
                bool initHasOpen = MainWindow.HasOpenDocumentDialog(appInit);
                Check(
                    !initOpen && initDepth == 0 && !initHasOpen,
                    "Initial window has DocumentDialogDepth == 0 [depth=" + initDepth.ToString(CultureInfo.InvariantCulture) + ", isOpen=" + initOpen.ToString() + ", hasOpen=" + initHasOpen.ToString() + ", appNull=" + (appInit == null).ToString() + "]",
                    lines,
                    failures);

                int outerDepthObserved = -1;
                bool outerIsOpenObserved = false;
                bool outerHasOpenObserved = false;
                int nestedDepthObserved = -1;
                int innerValueObserved = -1;
                int afterNestedDepthObserved = -1;
                bool appNullDuringModal = false;
                int appWindowCountDuringModal = -1;
                bool deferredWhileOpen = false;
                bool containsDuringModal = false;
                int queueCountWhileOpen = 0;

                window.RunModalDialog(delegate
                {
                    Application currentApp = Application.Current;
                    appNullDuringModal = currentApp == null;
                    appWindowCountDuringModal = currentApp != null ? currentApp.Windows.Count : -1;
                    outerDepthObserved = window.DocumentDialogDepth;
                    outerIsOpenObserved = window.IsDocumentDialogOpen;
                    outerHasOpenObserved = MainWindow.HasOpenDocumentDialog(currentApp);

                    innerValueObserved = window.RunModalDialog<int>(delegate
                    {
                        nestedDepthObserved = window.DocumentDialogDepth;
                        return 42;
                    });
                    afterNestedDepthObserved = window.DocumentDialogDepth;

                    DocumentActivation.DispatchFiles(currentApp, new string[] { deferred1 });
                    containsDuringModal = window.ContainsFile(deferred1);
                    deferredWhileOpen = !containsDuringModal;
                    Queue<string[]> queue = Field(null, typeof(DocumentActivation), "deferredDispatch") as Queue<string[]>;
                    queueCountWhileOpen = queue != null ? queue.Count : 0;
                });

                bool depthInsideOuter = outerDepthObserved == 1 && outerIsOpenObserved && outerHasOpenObserved;
                bool depthInsideNested = nestedDepthObserved == 2;
                bool depthAfterNested = innerValueObserved == 42 && afterNestedDepthObserved == 1;
                Check(
                    depthInsideOuter && depthInsideNested && depthAfterNested,
                    "RunModalDialog tracks nested DocumentDialogDepth cleanly [outerDepth=" + outerDepthObserved.ToString(CultureInfo.InvariantCulture) + ", isOpen=" + outerIsOpenObserved.ToString() + ", hasOpen=" + outerHasOpenObserved.ToString() + ", nestedDepth=" + nestedDepthObserved.ToString(CultureInfo.InvariantCulture) + ", innerVal=" + innerValueObserved.ToString(CultureInfo.InvariantCulture) + ", afterNestedDepth=" + afterNestedDepthObserved.ToString(CultureInfo.InvariantCulture) + ", appNull=" + appNullDuringModal.ToString() + ", winCount=" + appWindowCountDuringModal.ToString(CultureInfo.InvariantCulture) + "]",
                    lines,
                    failures);
                Check(
                    deferredWhileOpen && queueCountWhileOpen >= 1,
                    "DispatchFiles defers while modal document dialog is open [deferred=" + deferredWhileOpen.ToString() + ", containsDuringModal=" + containsDuringModal.ToString() + ", queueCount=" + queueCountWhileOpen.ToString(CultureInfo.InvariantCulture) + ", hasOpen=" + outerHasOpenObserved.ToString() + "]",
                    lines,
                    failures);
                Check(
                    window.DocumentDialogDepth == 0 && !window.IsDocumentDialogOpen,
                    "DocumentDialogDepth returns to 0 after RunModalDialog exits [depth=" + window.DocumentDialogDepth.ToString(CultureInfo.InvariantCulture) + ", isOpen=" + window.IsDocumentDialogOpen.ToString() + "]",
                    lines,
                    failures);

                bool flushedAfterClose = PumpUntil(delegate
                {
                    return window.ContainsFile(deferred1) &&
                        String.Equals((string)Field(window, typeof(MainWindow), "path"), deferred1, StringComparison.OrdinalIgnoreCase);
                }, 4000);
                Check(
                    flushedAfterClose,
                    "Deferred file opens automatically after modal dialog closes [flushed=" + flushedAfterClose.ToString() + ", contains=" + window.ContainsFile(deferred1).ToString() + ", path=" + Convert.ToString(Field(window, typeof(MainWindow), "path"), CultureInfo.InvariantCulture) + "]",
                    lines,
                    failures);

                bool threwExpected = false;
                bool deferred2WhileThrowing = false;
                try
                {
                    window.RunModalDialog(delegate
                    {
                        DocumentActivation.DispatchFiles(Application.Current, new string[] { deferred2 });
                        deferred2WhileThrowing = !window.ContainsFile(deferred2);
                        throw new InvalidOperationException("probe stub error");
                    });
                }
                catch (InvalidOperationException)
                {
                    threwExpected = true;
                }

                bool depthRestoredOnException = window.DocumentDialogDepth == 0 && !window.IsDocumentDialogOpen;
                bool flushedOnException = PumpUntil(delegate
                {
                    return window.ContainsFile(deferred2);
                }, 4000);
                Check(
                    threwExpected && deferred2WhileThrowing && depthRestoredOnException && flushedOnException,
                    "RunModalDialog restores depth and flushes deferred dispatch even if stub throws [threw=" + threwExpected.ToString() + ", deferredWhileOpen=" + deferred2WhileThrowing.ToString() + ", depth=" + window.DocumentDialogDepth.ToString(CultureInfo.InvariantCulture) + ", flushed=" + flushedOnException.ToString() + "]",
                    lines,
                    failures);

                DocumentActivation.DispatchFiles(Application.Current, new string[] { immediate });
                Pump();
                Check(
                    window.ContainsFile(immediate),
                    "DispatchFiles opens file immediately when no dialog is open [contains=" + window.ContainsFile(immediate).ToString() + ", path=" + Convert.ToString(Field(window, typeof(MainWindow), "path"), CultureInfo.InvariantCulture) + "]",
                    lines,
                    failures);
            }
            finally
            {
                DiscardWindow(window);
            }
        }
    }
}
#endif
