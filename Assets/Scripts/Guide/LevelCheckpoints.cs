using System;
using System.Collections.Generic;
using UnityEngine;

// 這個場景的關卡起點清單。暫停選單的「回到這一關開頭」會重新載入場景,這裡在場景開始時套用:
//   - 從哪個起點開始:GameProgress.PendingCheckpoint(沒有 = 第一個起點,也就是場景原本的出生點,不移動玩家)
//   - 玩家移到起點的位置、方向(先關 CharacterController 再設位置,照 StageManager.RestartLevel 的做法)
//   - 引導從第幾步開始(Guide Step 從 1 算;0 = 不指定,照 GuideRunner 原本的設定)
// 玩家進入某個起點的 Reach Zone 時,「目前這一關」就變成那個起點(只往後,不往回)。
public class LevelCheckpoints : MonoBehaviour
{
    [Serializable]
    public class Checkpoint
    {
        public string name = "出生點";
        [Tooltip("起點的位置和方向(玩家會被移到這裡)")]
        public Transform spawn;
        [Tooltip("玩家進入這個範圍 = 到了這一關(之後「回到這一關開頭」會回到這裡)。留空 = 只能當開頭的起點")]
        public GameZone reachZone;
        [Tooltip("從這一關開始時,引導從第幾步開始(從 1 算)。0 = 不指定")]
        [Min(0)] public int guideStep = 0;
    }

    public List<Checkpoint> checkpoints = new List<Checkpoint>();
    [Tooltip("玩家(有 CharacterController 的 Player)。留空 = 找 LizardLocomotion 所在的物件")]
    public Transform player;
    [Tooltip("留空 = 找場景裡第一個 GuideRunner")]
    public GuideRunner runner;

    int currentIndex = -1;
    public string CurrentName => currentIndex >= 0 && currentIndex < checkpoints.Count ? checkpoints[currentIndex].name : null;
    public int CurrentIndex => currentIndex;

    public Checkpoint Find(string checkpointName) => checkpoints.Find(c => c != null && c.name == checkpointName);

    // 由外部(例如吃滿螞蟻換關)把「目前這一關」設成某個起點,之後「回到這一關開頭」會回到那裡
    public bool SetCurrent(string checkpointName)
    {
        int i = checkpoints.FindIndex(c => c != null && c.name == checkpointName);
        if (i < 0) { Debug.LogWarning($"[Guide] 找不到關卡起點「{checkpointName}」", this); return false; }
        currentIndex = i;
        GameProgress.CurrentCheckpoint = CurrentName;
        Debug.Log($"[Guide] 目前這一關設為「{CurrentName}」");
        return true;
    }

    void Awake()
    {
        if (player == null) { var loco = FindFirstObjectByType<LizardLocomotion>(); if (loco != null) player = loco.transform; }
        if (runner == null) runner = FindFirstObjectByType<GuideRunner>();

        string wanted = GameProgress.PendingCheckpoint;
        GameProgress.PendingCheckpoint = null;
        currentIndex = 0;
        if (!string.IsNullOrEmpty(wanted))
        {
            int i = checkpoints.FindIndex(c => c != null && c.name == wanted);
            if (i >= 0) currentIndex = i;
            else Debug.LogWarning($"[Guide] 找不到關卡起點「{wanted}」,從第一個起點開始。", this);
        }
        if (checkpoints.Count == 0) { currentIndex = -1; return; }
        GameProgress.CurrentCheckpoint = CurrentName;

        // 引導步驟要在 GuideRunner.Start 之前設好
        var cp = checkpoints[currentIndex];
        if (runner != null && cp.guideStep > 0) runner.startStepNumber = cp.guideStep;
    }

    void Start()
    {
        if (currentIndex <= 0) return;   // 第一個起點 = 場景原本的出生點,不移動
        var cp = checkpoints[currentIndex];
        if (player == null || cp.spawn == null) return;
        var cc = player.GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        player.SetPositionAndRotation(cp.spawn.position, Quaternion.Euler(0f, cp.spawn.eulerAngles.y, 0f));
        if (cc != null) cc.enabled = true;
        Debug.Log($"[Guide] 從關卡起點「{cp.name}」開始 {cp.spawn.position}");
    }

    void Update()
    {
        if (player == null || checkpoints.Count == 0) return;
        for (int i = currentIndex + 1; i < checkpoints.Count; i++)
        {
            var z = checkpoints[i]?.reachZone;
            if (z == null || !z.Contains(player.position)) continue;
            currentIndex = i;
            GameProgress.CurrentCheckpoint = CurrentName;
            Debug.Log($"[Guide] 到了「{CurrentName}」(之後「回到這一關開頭」會回到這裡)");
            break;
        }
    }
}
