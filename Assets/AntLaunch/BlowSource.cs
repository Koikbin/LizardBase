using UnityEngine;

// 「吹」的輸入來源基底類別。子類別只要回報此刻有沒有在吹(ReadRaw)和力道(ReadPower01),
// 容許短暫中斷、連續吹了幾秒、開始/結束事件都在這裡統一處理。之後換成扳機版、麥克風版,使用端不用改。
//
// 規則:
// - ReadRaw 變 false 後,等 dropoutTolerance 秒才讓 IsBlowing 變 false;中斷內又變 true 就算同一次。
// - 中斷期間 HoldSeconds 暫停不累加,Power01 維持中斷前最後一次的值。
// - 沒在吹(IsBlowing 為 false)時,HoldSeconds 和 Power01 都是 0。
// - OnBlowEnd 傳入「最後一次 ReadRaw 為 true 時的 HoldSeconds」(不含結尾那段中斷)。
// - 計時一律用 Time.time。
public abstract class BlowSource : MonoBehaviour
{
    [Tooltip("ReadRaw 變 false 後,等這麼久(秒)才算停止吹。0 = 一放開就停止")]
    public float dropoutTolerance = 0f;

    public bool IsBlowing { get; private set; }
    // 此刻真的有在吹(ReadRaw 為 true)。容許中斷期間 IsBlowing 仍是 true,但這個是 false
    public bool IsRawBlowing { get; private set; }
    public float HoldSeconds { get; private set; }
    public float Power01 { get; private set; }

    public event System.Action OnBlowStart;
    public event System.Action<float> OnBlowEnd;

    // 子類別回報:此刻有沒有在吹
    protected abstract bool ReadRaw();
    // 子類別回報:此刻吹的力道 0~1(只在 ReadRaw 為 true 時讀)
    protected abstract float ReadPower01();

    float accumulated;    // 之前各段(已結束的段)累計的秒數
    float segmentStart;   // 目前這一段 ReadRaw 為 true 的開始時間
    float lastRawTime;    // 最後一次 ReadRaw 為 true 的時間
    bool inSegment;       // 目前是否在 ReadRaw 為 true 的段內(false = 中斷中)

    protected virtual void Update()
    {
        float now = Time.time;
        bool raw = ReadRaw();
        IsRawBlowing = raw;

        if (raw)
        {
            if (!IsBlowing)
            {
                IsBlowing = true;
                accumulated = 0f;
                segmentStart = now;
                inSegment = true;
                lastRawTime = now;
                HoldSeconds = 0f;
                Power01 = Mathf.Clamp01(ReadPower01());
                OnBlowStart?.Invoke();
                return;
            }

            if (!inSegment)
            {
                // 中斷內又吹了:接著算,中斷那段不算
                segmentStart = now;
                inSegment = true;
            }
            lastRawTime = now;
            HoldSeconds = accumulated + (now - segmentStart);
            Power01 = Mathf.Clamp01(ReadPower01());
            return;
        }

        if (!IsBlowing) return;

        if (inSegment)
        {
            // 這一幀開始中斷:累計到最後一次為 true 的時間,HoldSeconds 停住
            accumulated += lastRawTime - segmentStart;
            inSegment = false;
            HoldSeconds = accumulated;
        }

        if (now - lastRawTime >= dropoutTolerance) EndBlow();
    }

    void EndBlow()
    {
        float held = accumulated;
        IsBlowing = false;
        inSegment = false;
        HoldSeconds = 0f;
        Power01 = 0f;
        OnBlowEnd?.Invoke(held);
    }

    protected virtual void OnDisable()
    {
        // 停用時如果還在吹,當作結束(仍會發 OnBlowEnd)
        IsRawBlowing = false;
        if (!IsBlowing) return;
        if (inSegment) accumulated += lastRawTime - segmentStart;
        EndBlow();
    }
}
