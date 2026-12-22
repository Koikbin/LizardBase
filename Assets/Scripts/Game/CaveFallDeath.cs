using System.Collections;
using UnityEngine;

// 地洞關:從石頭上掉下去(掉進深坑)= 死掉,重新載入場景、從這一關的起點重來。
// 照天敵關死掉的做法(HeronLevel.Die / Restart):GameProgress.PendingCheckpoint = 起點 → 淡出 → 重新載入。
// MissionHub.CurrentLevel 是 static,重新載入後 MissionHub.Start 會直接回到進行中的關卡(地洞)。
//
// 判斷:地洞關進行中(MissionHub.IsPlaying(levelId)),玩家腳底(CharacterController 下緣)進到 Pit Zone 方框裡。
// Pit Zone 擺在深坑裡、石頭下方(石頭頂約 y 14.2,坑底約 y 7~9),上緣比石頭低一點,在石頭上走、跳不會誤觸。
public class CaveFallDeath : MonoBehaviour
{
    [Tooltip("深坑範圍(方框)。腳底進到這裡 = 掉下去了")]
    public GameZone pitZone;
    [Tooltip("只在這一關進行中才會死(MissionHub 關卡 id)")]
    public string levelId = "cave";
    [Tooltip("重新載入後從哪個起點開始(LevelCheckpoints 的名稱)")]
    public string restartCheckpoint = "地洞起點";
    [Tooltip("掉下去後幾秒才淡出重新載入(先讓玩家看到自己掉下去、看到字幕)")]
    [Min(0f)] public float restartDelay = 2f;

    [Header("字幕")]
    public GuideRunner lineRunner;
    [TextArea(1, 3)] public string deathLine = "掉下去了！\n從這一關的開頭重新開始";
    public string speaker = "";

    [Header("玩家(留空 = 自動找)")]
    public LizardLocomotion locomotion;
    public CharacterController controller;

    public bool logEvents = true;

    const string LockReason = "掉進地洞深坑";
    bool dead;

    void Start()
    {
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (controller == null && locomotion != null) controller = locomotion.GetComponent<CharacterController>();
        if (pitZone == null) Debug.LogWarning("[CaveFallDeath] 沒有指定深坑範圍(Pit Zone),掉下去不會死。", this);
    }

    void Update()
    {
        if (dead || pitZone == null || controller == null) return;
        if (!string.IsNullOrEmpty(levelId) && !MissionHub.IsPlaying(levelId)) return;
        Vector3 feet = controller.bounds.center + Vector3.down * controller.bounds.extents.y;
        if (pitZone.Contains(feet) || pitZone.Contains(controller.bounds.center)) StartCoroutine(Die());
    }

    IEnumerator Die()
    {
        dead = true;
        if (logEvents) Debug.Log($"[CaveFallDeath] 掉進深坑 {controller.bounds.center:F2},{restartDelay:F1} 秒後從「{restartCheckpoint}」重來", this);
        GuideEvents.Raise("cave_fall_dead");
        if (locomotion != null && locomotion.MoveBlockedBy == null) locomotion.MoveBlockedBy = LockReason;
        foreach (var t in FindObjectsByType<TongueTrigger>(FindObjectsSortMode.None)) t.DropCaught();
        Say(deathLine);

        yield return new WaitForSeconds(restartDelay);

        string path = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
        if (!GuideSceneTransition.CanLoad(path)) { Debug.LogWarning($"[CaveFallDeath] {path} 不在 App 裡,無法重新載入", this); yield break; }
        GameProgress.PendingCheckpoint = restartCheckpoint;
        yield return GuideSceneTransition.FadeOutAndLoad(path);
    }

    void Say(string line)
    {
        if (lineRunner == null || string.IsNullOrWhiteSpace(line)) return;
        if (lineRunner.IsRunning) lineRunner.Stop();
        var script = ScriptableObject.CreateInstance<GuideScript>();
        script.name = "地洞掉落台詞(執行時產生)";
        script.defaultSpeaker = speaker;
        script.steps.Add(new GuideStep { note = "地洞掉落", line = line, allowContinue = false });
        lineRunner.script = script;
        lineRunner.startStepNumber = 1;
        lineRunner.Play();
    }
}
