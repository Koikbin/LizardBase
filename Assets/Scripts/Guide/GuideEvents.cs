using System;
using UnityEngine;

// AI 引導系統的事件中心。任何腳本都可以發出事件:
//     GuideEvents.Raise("ate_ant");
// GuideRunner 訂閱 Raised,依照台詞資料決定要進下一步、顯示條件提示,或忽略。
// 「繼續」也是一個事件(GuideEvents.Continue = "continue"),實體按鈕、搖桿、鍵盤都只是發這個事件。
//
// 進 Play 時怎麼清掉舊訂閱:
//   專案目前 Enter Play Mode Options 開著但選項是 0,每次進 Play 仍會重新載入程式(Domain Reload),
//   靜態事件自然變回空的。為了以後有人關掉 Domain Reload,下面的 ResetOnPlay 用
//   RuntimeInitializeOnLoadMethod(SubsystemRegistration) 在每次進 Play、任何場景物件 Awake 之前
//   把 Raised 設成 null,上一次 Play 留下的訂閱(指向已被銷毀的物件)就不會被呼叫。
public static class GuideEvents
{
    public const string Continue = "continue";

    // 參數 = 事件名稱(已去掉前後空白)
    public static event Action<string> Raised;

    public static void Raise(string eventName)
    {
        if (string.IsNullOrWhiteSpace(eventName)) return;
        eventName = eventName.Trim();

        var handlers = Raised;
        if (handlers == null) return;
        // 一個訂閱者出錯,不要讓其他訂閱者收不到
        foreach (Action<string> h in handlers.GetInvocationList())
        {
            try { h(eventName); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay()
    {
        Raised = null;
    }
}
