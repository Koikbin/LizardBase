using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

// 台詞文字 → 語音檔的對照表。
// 用「台詞文字」對照(去掉空白、換行、全形空白和 <標籤> 之後比對),因為天敵關、沼澤這些執行時才產生的台詞
// 每次都是新的 GuideScript、步驟永遠是 0,只有文字是固定的。
// 由選單 LizardBase/語音/1. 收集台詞 建立和更新,不用手動編輯(要改語速、音調可以直接改這裡或改 CSV)。
[CreateAssetMenu(menuName = "LizardBase/語音對照表", fileName = "VoiceBank")]
public class VoiceBank : ScriptableObject
{
    [Serializable]
    public class Entry
    {
        [Tooltip("檔名(不含副檔名),例如 LabGuideScript_s05_p2、HeronLevel_warningLine")]
        public string id;
        [TextArea(1, 4)] public string text;
        [Tooltip("台詞從哪裡來(給人看)")]
        public string source;
        [Tooltip("這句顯示幾秒。0 = 等玩家動作或按繼續,不限長度")]
        public float seconds;
        [Tooltip("Azure 聲音名稱。空的 = 用產生腳本的預設聲音")]
        public string voice = "";
        [Tooltip("語速,例如 +15% 或 -10%。空的 = 正常")]
        public string rate = "";
        [Tooltip("音調,例如 +5% 。空的 = 正常")]
        public string pitch = "";
        public AudioClip clip;
    }

    public List<Entry> entries = new List<Entry>();

    Dictionary<string, Entry> map;

    void OnEnable() { map = null; }
    void OnValidate() { map = null; }

    // 比對用的 key:去掉 <標籤>、所有空白(含換行、全形空白)
    public static string Normalize(string s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        bool inTag = false;
        foreach (char c in s)
        {
            if (c == '<') { inTag = true; continue; }
            if (inTag) { if (c == '>') inTag = false; continue; }
            if (char.IsWhiteSpace(c) || c == '　') continue;
            sb.Append(c);
        }
        return sb.ToString();
    }

    public void Rebuild()
    {
        map = new Dictionary<string, Entry>();
        foreach (var e in entries)
        {
            if (e == null) continue;
            string k = Normalize(e.text);
            if (k.Length > 0 && !map.ContainsKey(k)) map[k] = e;
        }
    }

    public Entry Find(string text)
    {
        if (map == null) Rebuild();
        string k = Normalize(text);
        if (k.Length == 0) return null;
        if (map.TryGetValue(k, out var e)) return e;
        // 有說話者前綴(「AI：台詞」)時去掉前綴再找一次
        int sep = k.IndexOf('：');
        if (sep > 0 && sep <= 12 && map.TryGetValue(k.Substring(sep + 1), out e)) return e;
        return null;
    }

    public Entry FindById(string id)
    {
        foreach (var e in entries) if (e != null && e.id == id) return e;
        return null;
    }
}
