# AI 引導配音：安裝與使用

## 檔案

| 檔案 | 放到專案的位置 | 用途 |
|---|---|---|
| `VoiceBank.cs` | `Assets/Scripts/Voice/` | 台詞文字 → 語音檔的對照表（ScriptableObject） |
| `VoiceGuide.cs` | `Assets/Scripts/Voice/` | 訂閱所有 GuideRunner 的 `LineChanged`，用 2D AudioSource 播語音 |
| `Editor/VoiceTools.cs` | `Assets/Scripts/Voice/Editor/` | 選單「LizardBase/語音」：收集台詞、連結語音檔、列出狀態；並自動套用語音檔的匯入設定 |
| `azure_tts.py` | `VoiceGen/`（專案根目錄，**不在** Assets 裡） | 讀 CSV，呼叫 Azure 產生 wav |

另外要改兩個現有檔案（第 1 節），改動都很小。

---

## 1. 要改的現有程式

### 1.1 `GuideRunner.cs`：自動前進等語音講完（必改，VoiceGuide 會用到）

**(a)** 在 `public bool logEvents = true;` 下面加：

```csharp
    [Tooltip("自動前進、完成句要等配音講完(VoiceGuide 會設定 VoiceHoldUntil)。沒有語音的台詞不受影響")]
    public bool waitForVoice = true;
    // VoiceGuide 播這個 runner 的語音時設成語音結束的時間;沒在播 = -1
    public float VoiceHoldUntil { get; set; } = -1f;
    bool WaitingForVoice => waitForVoice && Time.time < VoiceHoldUntil;
```

**(b)** `Update()` 裡：

```csharp
// 原本
            if (Time.time < pendingAdvanceAt) return;
// 改成(完成句也等語音講完)
            if (Time.time < pendingAdvanceAt || (IsShowingCompleteLine && !pausingAfter && WaitingForVoice)) return;
```

```csharp
// 原本
        if (step.autoAdvanceSeconds > 0f && t >= step.autoAdvanceSeconds)
// 改成
        if (step.autoAdvanceSeconds > 0f && t >= step.autoAdvanceSeconds && !WaitingForVoice)
```

**(c)** 在 `SetPage()`、`ShowCompleteLine()`、`Stop()` 三個方法的第一行各加一行：

```csharp
        VoiceHoldUntil = -1f;
```

**這裡只擋「計時自動前進」。** 等玩家動作的步驟（完成事件、按繼續），玩家一做完就照常前進，語音會立刻被切掉。

### 1.2 `BlowMicDetector.cs`：語音播放時不開新的吹氣閘門（建議先測再決定）

**(a)** 欄位區（例如 `string _closeReason = "normal";` 下面）加：

```csharp
    bool _voiceBlockLogged;
```

**(b)** `Analyze()` 裡：

```csharp
// 原本
        // 底噪：閘門關閉時才更新
        if (!GateOpen) PushNoise(HiDb, dt);
// 改成
        // 底噪：閘門關閉時才更新；配音播放中也不更新（不要把配音當成底噪）
        bool voiceGuard = VoiceGuide.MicGuardActive;
        if (!GateOpen && !voiceGuard) PushNoise(HiDb, dt);
```

在 `bool cond = ...;` 那一行**後面**加：

```csharp
        // 配音播放中不開新的閘門（已經開著的照常維持，玩家正在吹不會被切斷）
        if (voiceGuard && !GateOpen && cond)
        {
            cond = false;
            if (!_voiceBlockLogged) { AddEvent("voice_block"); _voiceBlockLogged = true; }
        }
        if (!voiceGuard) _voiceBlockLogged = false;
```

`VoiceGuide` 會在 blowlog 的 event 欄記下 `voice_start_<id>`、`voice_end_<id>`、`voice_stop_<id>`。`voice_block` 代表「這時候本來會開閘門，被語音保護擋掉了」。

### 1.3（不用改）`GuideSubtitle`

`VoiceGuide` 直接讀 `GuideSubtitle.Suppressed`。天敵關把主引導的字幕藏起來時，主引導的語音也會跟著靜音。它靠 `GuideSubtitle.runner` 自動找到每個 runner 對應的字幕。

---

## 2. 場景設定（實驗室、場景1.0 各做一次）

1. 新增一個空物件 `配音`，掛上 `VoiceGuide`，`Bank` 指定 `Assets/Audio/Voice/VoiceBank.asset`（執行「1. 收集台詞」後才會產生）。
2. `Runners` 清單留空，會自動加入場景裡全部的 GuideRunner，優先權都是 0（新的一句蓋掉舊的）。場景1.0 建議手動填：

| Runner | Priority | Guard Mic | runner 上的 Wait For Voice |
|---|---|---|---|
| `AIGuide_Scene1`（主引導） | 0 | ✓ | ✓ |
| `沼澤台詞` | 1 | ✓ | ✓ |
| `天敵引導` | 2 | 先 ✓，測完再決定（見第 4 節） | ✓（字幕會留到語音講完；天敵關下一句會直接蓋掉，所以不會拖延流程） |
| `沼澤死亡引導`、`失溫引導` | 3 | ✓ | ✓ |

3. 背景音樂現在沒有，所以**沒有做音量閃避（ducking）**。以後加了背景音樂，再用 AudioMixer Snapshot 補上。

---

## 3. 產生語音的流程

1. **收集**：Unity 開實驗室場景，執行 `LizardBase/語音/1. 收集台詞`。再開場景1.0，再執行一次。兩次的結果會累加，產生：
   - `Assets/Audio/Voice/VoiceBank.asset`
   - `VoiceGen/voice_lines.csv`（欄位：id、text、seconds、voice、rate、pitch、source）
2. **調整（可選）**：用 Excel 打開 CSV，改 `voice`、`rate`、`pitch` 三欄。天敵關的台詞預設是 `rate=+15%`。下次收集時，這三欄會讀回 VoiceBank。**要改台詞文字的話，改程式或場景，不要改 CSV。**
3. **產生**：在專案根目錄執行：
   ```
   python VoiceGen/azure_tts.py --dry       # 先看會念什麼（換行會變成停頓）
   python VoiceGen/azure_tts.py --try 3     # 試聽 3 句
   python VoiceGen/azure_tts.py             # 全部
   ```
   已經產生過、而且台詞和設定都沒變的句子，會自動跳過。紀錄存在 `VoiceGen/.voice_manifest.json`，請一起 commit，換電腦才不會全部重做。
4. **連結**：回 Unity 執行 `LizardBase/語音/2. 連結語音檔`，Console 會列出還沒配音的句子，以及比顯示時間長的句子。

**以後改了台詞**：重跑 1 → 3 → 4。「1. 收集台詞」會在 Console 列出哪些句子改過，並清掉那幾句的舊語音，第 3 步只會重做這幾句。

**檔名用 id**（例如 `LabGuideScript_s05_p2.wav`、`HeronLevel_warningLine.wav`）；**對照用文字**（去掉空白、換行、全形空白之後比對），因為執行時才產生的台詞只拿得到文字。兩個地方的文字完全一樣時，會共用同一個語音檔，例如 `filledLine` 和 `blockedLine`。

---

## 4. 上頭盔要測的事

1. **喇叭會不會誤觸發吹氣（最重要）**：先把 `VoiceGuide` 的 `Mic Guard` 取消勾選，走一次實驗室，過程中都不要吹，然後打開 blowlog，看 `voice_start_*` 到 `voice_end_*` 之間有沒有出現 `gate_open`。
   - **沒有** → 喇叭聲沒收進麥克風，`天敵引導` 的 Guard Mic 可以關掉，天敵關就能邊聽邊吹。
   - **有** → 保持 Guard Mic 勾選。天敵關的台詞要盡量短，玩家才不會吹不出來。
   - 順便確認「天敵出現」的方波音效會不會誤觸發。如果會，`HeronSfx` 播的時候也需要同樣的保護。
2. **太長的台詞**：「2. 連結語音檔」列出的句子要處理，特別是天敵關 4 秒的句子。`freezeLine`（「身體僵住了！」）程式裡只顯示 2 秒，但收集工具找不到它的秒數欄位，所以不會被列出來，請手動試聽。
3. **Nova7 的讀音**：如果念得怪，在 `azure_tts.py` 的 `SUBSTITUTIONS` 加一筆替換。這只影響語音，不影響字幕。
4. **任務結束**：`MissionEndSequence` 播完成句後，過 `lineSeconds + 0.3` 秒就會強制 `Stop()`，語音比 4 秒長的話會被切掉。
5. **量測失敗重來**：實驗室第 7 步最後一頁會再念一次，這是刻意的，因為這時候玩家需要重新聽到指示。

---

## 5. 沒有處理的

- `MissionEndSequence.endText`（「外星任務結束」）是直接寫到 UI 上的，沒有經過 GuideRunner，所以不會有語音。要配音的話，在 `MissionEndSequence.cs:193` 旁邊另外播一個 AudioClip。
- 操作說明（`instruction`、`SetExtraInstruction`）不配音。
- 收集工具只掃這幾個元件：`HeronLevel`、`HeronAimHint`、`SwampVitality`、`MissionEndSequence`、`HeronGuideLines`、`CaveColdController`，而且只收字串欄位名稱以 `Line` 結尾的。以後有新的台詞元件，請加進 `VoiceTools.SceneComponents`。
- 停用中的元件（例如 `HeronGuideLines`）不收集。
