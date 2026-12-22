using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 選單 LizardBase/語音:
//   1. 收集台詞:所有 GuideScript 資產 + 「目前開著的場景」裡台詞元件的 *Line 欄位 → VoiceBank + VoiceGen/voice_lines.csv
//      實驗室和場景1.0 各開一次跑一次(會累加,不會清掉另一個場景的台詞)。
//      編號(id)不會重複使用:台詞改過就給新編號(_v2、_v3…),舊的句子和語音留著,所以不會把舊語音配到新字幕。
//   2. 連結語音檔:Assets/Audio/Voice/Clips/<id>.wav → VoiceBank 的 clip,並列出還沒配音、太長的句子。
//   3. 列出狀態:只檢查不改。
//
// CSV 是給產生語音的腳本用的;voice / rate / pitch 三欄可以直接在 CSV 改,下次「收集台詞」會讀回 VoiceBank。
public static class VoiceTools
{
    const string VoiceDir = "Assets/Audio/Voice";
    const string ClipDir = VoiceDir + "/Clips";
    const string BankPath = VoiceDir + "/VoiceBank.asset";
    const string CsvPath = "VoiceGen/voice_lines.csv";   // 專案根目錄,不在 Assets 裡

    // 場景裡要掃的元件(類別名稱)。新增有台詞的元件就加在這裡
    static readonly string[] SceneComponents =
    {
        "HeronLevel", "HeronAimHint", "SwampVitality", "MissionEndSequence", "HeronGuideLines", "CaveColdController",
        "MissionHub", "LabMissionSuccess", "CaveFallDeath", "TongueStickFeedback", "FallOutGuard",
    };

    // 這些元件的台詞預設講快一點(有時間壓力)
    static readonly HashSet<string> UrgentComponents = new HashSet<string> { "HeronLevel", "HeronAimHint", "HeronGuideLines" };
    const string UrgentRate = "+15%";

    // ---------- 1. 收集 ----------

    [MenuItem("LizardBase/語音/1. 收集台詞(GuideScript 資產 + 目前開啟的場景)")]
    static void Collect()
    {
        var bank = LoadOrCreateBank();
        var csvOverrides = ReadCsvOverrides();
        int added = 0, changed = 0, same = 0, skippedDup = 0;
        var log = new StringBuilder();
        var seen = new HashSet<string>();   // 這次收集用到的編號

        void Add(string id, string text, string source, float seconds, string defaultRate)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            text = text.Replace("\r", "").Trim();
            string key = VoiceBank.Normalize(text);

            // 先找一模一樣的文字 → 共用那個語音(步驟順序改了、編號不同也沿用)
            var byText = bank.entries.FirstOrDefault(e => VoiceBank.Normalize(e.text) == key);
            if (byText != null)
            {
                byText.text = text;
                if (!seen.Add(byText.id))
                {
                    // 這次收集裡另一個地方也用同一句:來源都列出來,秒數取短的
                    if (!byText.source.Contains(source)) byText.source += " ; " + source;
                    byText.seconds = byText.seconds <= 0f ? seconds : (seconds <= 0f ? byText.seconds : Mathf.Min(byText.seconds, seconds));
                    skippedDup++;
                    return;
                }
                byText.source = source;
                byText.seconds = seconds;
                same++;
                return;
            }

            // 編號已經給了別的句子 → 換新編號,舊語音檔不會被誤用
            var old = bank.FindById(id);
            if (old != null)
            {
                int v = 2;
                while (bank.FindById($"{id}_v{v}") != null) v++;
                string newId = $"{id}_v{v}";
                log.AppendLine($"台詞改過:{id} → 新編號 {newId}\n  舊:{old.text.Replace("\n", " / ")}\n  新:{text.Replace("\n", " / ")}");
                id = newId;
                changed++;
            }
            else added++;
            seen.Add(id);
            bank.entries.Add(new VoiceBank.Entry { id = id, text = text, source = source, seconds = seconds, rate = defaultRate ?? "" });
        }

        // GuideScript 資產
        foreach (var guid in AssetDatabase.FindAssets("t:GuideScript"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var gs = AssetDatabase.LoadAssetAtPath<GuideScript>(path);
            if (gs == null) continue;
            for (int i = 0; i < gs.steps.Count; i++)
            {
                var s = gs.steps[i];
                if (s == null) continue;
                string baseId = $"{gs.name}_s{i + 1:00}";
                string src = $"{path} 第{i + 1}步{(string.IsNullOrEmpty(s.note) ? "" : "(" + s.note + ")")}";
                var pages = s.Pages();
                for (int p = 0; p < pages.Length; p++)
                    Add(pages.Length > 1 ? $"{baseId}_p{p + 1}" : baseId, pages[p],
                        pages.Length > 1 ? $"{src} 第{p + 1}頁" : src, s.autoAdvanceSeconds, null);
                Add(baseId + "_done", s.completeLine, src + " 完成句", s.completeLineSeconds, null);
                Add(baseId + "_hint", s.hintLine, src + " 逾時提示", 0f, null);
                if (s.conditionalHints != null)
                    for (int c = 0; c < s.conditionalHints.Count; c++)
                    {
                        var h = s.conditionalHints[c];
                        if (h == null) continue;
                        Add($"{baseId}_c{c + 1}", h.line, $"{src} 條件提示({string.Join(",", h.events)})", h.displaySeconds, null);
                    }
            }
        }

        // 目前開著的場景
        var typeSet = new HashSet<string>(SceneComponents);
        for (int si = 0; si < EditorSceneManager.sceneCount; si++)
        {
            var scene = EditorSceneManager.GetSceneAt(si);
            if (!scene.isLoaded) continue;
            foreach (var root in scene.GetRootGameObjects())
            foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                string type = mb.GetType().Name;
                // 關卡說明面板:念下方說明,編號 InfoPanel_<物件名稱>
                if (mb is InfoPanel ip)
                {
                    if (ip.enabled && ip.speakBody)
                        Add($"InfoPanel_{ip.gameObject.name}", ip.SpokenText, $"{scene.name} / {GetPath(ip.transform)} . 說明", 0f, null);
                    continue;
                }
                // 校準地面提醒:字幕下面的補充說明,出現時念一次
                if (mb is GuideGroundReminder gr)
                {
                    if (gr.enabled) Add("GuideGroundReminder_reminder", gr.reminder, $"{scene.name} / {GetPath(gr.transform)} . reminder", 0f, null);
                    continue;
                }
                if (!typeSet.Contains(type)) continue;
                // 元件本身取消勾選 = 不用(例如停用中的 HeronGuideLines);物件沒啟用的照收(有些物件是之後才打開)
                if (!mb.enabled)
                {
                    log.AppendLine($"略過停用的元件:{scene.name} / {GetPath(mb.transform)} ({type})");
                    continue;
                }
                // MissionHub 的完成句是格式字串(你成功完成{0}任務了！),{0} = 關卡名稱:每一關各收一句
                if (mb is MissionHub hub && !string.IsNullOrWhiteSpace(hub.completeFormat))
                    foreach (var lv in hub.levels)
                        if (lv != null && !string.IsNullOrWhiteSpace(lv.id))
                            Add($"MissionHub_{lv.id.Trim()}_completeFormat", string.Format(hub.completeFormat, lv.displayName),
                                $"{scene.name} / {GetPath(mb.transform)} . completeFormat({lv.displayName})", 0f, null);
                var so = new SerializedObject(mb);
                var it = so.GetIterator();
                bool enter = true;
                while (it.NextVisible(enter))
                {
                    enter = it.propertyType == SerializedPropertyType.Generic;   // 清單裡的台詞也要收(MissionHub 的 levels)
                    if (it.propertyType != SerializedPropertyType.String || !it.name.EndsWith("Line")) continue;
                    float secs = FindSeconds(so, it.name);
                    string lineId = $"{type}_{LineKey(so, it)}";
                    string src = $"{scene.name} / {GetPath(mb.transform)} . {it.propertyPath}";
                    string rate = UrgentComponents.Contains(type) ? UrgentRate : null;
                    // 和 GuideStep 一樣用 || 分頁
                    var parts = it.stringValue.Split(new[] { GuideStep.PageSeparator }, System.StringSplitOptions.None);
                    for (int p = 0; p < parts.Length; p++)
                        Add(parts.Length > 1 ? $"{lineId}_p{p + 1}" : lineId, parts[p],
                            parts.Length > 1 ? $"{src} 第{p + 1}頁" : src, secs, rate);
                }
            }
        }

        // CSV 裡手動改過的 voice / rate / pitch 讀回來
        foreach (var e in bank.entries)
            if (csvOverrides.TryGetValue(e.id, out var o)) { e.voice = o.voice; e.rate = o.rate; e.pitch = o.pitch; }

        bank.entries.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
        bank.Rebuild();
        EditorUtility.SetDirty(bank);
        AssetDatabase.SaveAssets();
        WriteCsv(bank);

        Debug.Log($"[Voice] 收集完成:新增 {added}、台詞改過 {changed}、沒變 {same}、和別句文字相同(共用語音){skippedDup}。共 {bank.entries.Count} 句。\n" +
                  $"CSV:{Path.GetFullPath(CsvPath)}\n{log}", bank);
        Selection.activeObject = bank;
    }

    // 清單裡的台詞:用那一項的 id 欄位當名稱(例如 levels 裡的 forest → forest_startLine),沒有 id 就用第幾項
    static string LineKey(SerializedObject so, SerializedProperty line)
    {
        string path = line.propertyPath;
        int dot = path.LastIndexOf('.');
        if (dot < 0) return line.name;
        string parent = path.Substring(0, dot);
        var id = so.FindProperty(parent + ".id");
        string name = id != null && id.propertyType == SerializedPropertyType.String && !string.IsNullOrWhiteSpace(id.stringValue)
            ? id.stringValue.Trim()
            : parent.Replace(".Array.data[", "").Replace("]", "").Replace(".", "_");
        return $"{name}_{line.name}";
    }

    // 秒數:先找「欄位名 + Seconds」(例如 stunLineSeconds),再找 lineSeconds,最後找 reportLine → reportSeconds。找不到 = 0
    static float FindSeconds(SerializedObject so, string lineField)
    {
        foreach (var n in new[] { lineField + "Seconds", "lineSeconds", lineField.Substring(0, lineField.Length - "Line".Length) + "Seconds" })
        {
            var p = so.FindProperty(n);
            if (p != null && p.propertyType == SerializedPropertyType.Float) return p.floatValue;
        }
        return 0f;
    }

    static string GetPath(Transform t)
    {
        var parts = new List<string>();
        for (; t != null; t = t.parent) parts.Insert(0, t.name);
        return string.Join("/", parts);
    }

    // ---------- 2. 連結 ----------

    [MenuItem("LizardBase/語音/2. 連結語音檔(Clips 資料夾 → VoiceBank)")]
    static void Link()
    {
        var bank = LoadOrCreateBank();
        AssetDatabase.Refresh();
        int linked = 0;
        foreach (var e in bank.entries)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{ClipDir}/{e.id}.wav");
            if (clip != null && e.clip != clip) { e.clip = clip; linked++; }
        }
        EditorUtility.SetDirty(bank);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Voice] 新連結 {linked} 句。", bank);
        Report(bank);
    }

    // ---------- 3. 狀態 ----------

    [MenuItem("LizardBase/語音/3. 列出狀態(沒配音、太長)")]
    static void ReportMenu() => Report(LoadOrCreateBank());

    static void Report(VoiceBank bank)
    {
        var missing = bank.entries.Where(e => e.clip == null).ToList();
        var tooLong = bank.entries.Where(e => e.clip != null && e.seconds > 0f && e.clip.length > e.seconds + 0.05f).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"[Voice] 共 {bank.entries.Count} 句:有語音 {bank.entries.Count - missing.Count}、還沒配音 {missing.Count}、比顯示時間長 {tooLong.Count}");
        if (missing.Count > 0)
        {
            sb.AppendLine("— 還沒配音 —");
            foreach (var e in missing) sb.AppendLine($"  {e.id}:{e.text.Replace("\n", " / ")}");
        }
        if (tooLong.Count > 0)
        {
            sb.AppendLine("— 語音比顯示時間長(會被切掉:縮短台詞、加快語速,或加長秒數)—");
            foreach (var e in tooLong) sb.AppendLine($"  {e.id}:語音 {e.clip.length:F1}s > 顯示 {e.seconds:F1}s　{e.text.Replace("\n", " / ")}");
        }
        Debug.Log(sb.ToString(), bank);
    }

    // ---------- 共用 ----------

    static VoiceBank LoadOrCreateBank()
    {
        var bank = AssetDatabase.LoadAssetAtPath<VoiceBank>(BankPath);
        if (bank != null) return bank;
        Directory.CreateDirectory(ClipDir);
        AssetDatabase.Refresh();
        bank = ScriptableObject.CreateInstance<VoiceBank>();
        AssetDatabase.CreateAsset(bank, BankPath);
        AssetDatabase.SaveAssets();
        return bank;
    }

    // CSV 欄位:id,text,seconds,voice,rate,pitch,source
    // text 裡的換行寫成 \n(兩個字元),產生腳本會換成停頓
    static void WriteCsv(VoiceBank bank)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CsvPath));
        var sb = new StringBuilder();
        sb.AppendLine("id,text,seconds,voice,rate,pitch,source");
        foreach (var e in bank.entries)
            sb.AppendLine(string.Join(",", new[]
            {
                Q(e.id), Q(e.text.Replace("\n", "\\n")), e.seconds.ToString("0.##", CultureInfo.InvariantCulture),
                Q(e.voice), Q(e.rate), Q(e.pitch), Q(e.source),
            }));
        File.WriteAllText(CsvPath, sb.ToString(), new UTF8Encoding(true));   // 有 BOM,Excel 開才不會亂碼
    }

    static string Q(string s)
    {
        s ??= "";
        return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    static Dictionary<string, (string voice, string rate, string pitch)> ReadCsvOverrides()
    {
        var d = new Dictionary<string, (string, string, string)>();
        if (!File.Exists(CsvPath)) return d;
        var rows = ParseCsv(File.ReadAllText(CsvPath, Encoding.UTF8).TrimStart('﻿'));
        if (rows.Count == 0) return d;
        var head = rows[0];
        int iId = head.IndexOf("id"), iV = head.IndexOf("voice"), iR = head.IndexOf("rate"), iP = head.IndexOf("pitch");
        if (iId < 0) return d;
        string Get(List<string> r, int i) => i >= 0 && i < r.Count ? r[i].Trim() : "";
        for (int k = 1; k < rows.Count; k++)
        {
            var r = rows[k];
            string id = Get(r, iId);
            if (id.Length > 0) d[id] = (Get(r, iV), Get(r, iR), Get(r, iP));
        }
        return d;
    }

    static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool q = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (q)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') q = false;
                else cell.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') { row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = new List<string>(); }
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }
}

// Assets/Audio/Voice 底下的語音檔自動套用 Quest 用的匯入設定
public class VoiceClipImport : AssetPostprocessor
{
    void OnPreprocessAudio()
    {
        if (!assetPath.Replace('\\', '/').StartsWith("Assets/Audio/Voice/")) return;
        var ai = (AudioImporter)assetImporter;
        ai.forceToMono = true;
        ai.loadInBackground = false;
        var s = ai.defaultSampleSettings;
        s.loadType = AudioClipLoadType.CompressedInMemory;
        s.compressionFormat = AudioCompressionFormat.Vorbis;
        s.quality = 0.6f;
        s.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
        s.preloadAudioData = true;   // 第一次播放不卡
        ai.defaultSampleSettings = s;
    }
}
