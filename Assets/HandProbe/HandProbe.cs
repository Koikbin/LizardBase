using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

// 手部追蹤可行性測試(probe/hand-tracking 分支,只用在 HandTrackingProbe 場景,不碰遊戲腳本)。
// 每幀算出左右手的追蹤狀態、高度、捏合、握拳、往後速度,以及上半身追蹤的手肘角度;
// 錄製中每幀寫一行 CSV 到 persistentDataPath/HandProbe/handprobe_日期_時間.csv。
//
// 座標:OVRManager 用 Floor Level,TrackingSpace 的 y = 0 就是頭盔設定的地面,所以「離地高度」= 手腕在 TrackingSpace 的 y。
// Wide Motion Mode:OVRManager.wideMotionModeHandPosesEnabled(SDK 207 每幀同步給 OVRPlugin.SetWideMotionMode2HandPosesEnabled)。
//   手的位置是不是推算出來的 = OVRHand.PoseSourceInferred(OVRPlugin.GetHandPoseSourceInferred)。
// 上半身追蹤:執行時申請 BODY_TRACKING 權限、要求 High 精度(只在這個場景,不改專案的 OculusRuntimeSettings)。
// 這個場景不開「手和手把同時追蹤」(Multimodal),Body API 不能和它一起用。
public class HandProbe : MonoBehaviour
{
    [Header("參考(Hand Probe Builder 會接好)")]
    public OVRCameraRig rig;
    public OVRManager manager;
    public OVRHand leftHand, rightHand;
    public OVRSkeleton leftSkeleton, rightSkeleton;
    public OVRBody body;

    [Header("雙手往後拉")]
    [Tooltip("兩手沿頭部前方(水平)往後的速度都超過這個值(公尺/秒)才算一次")]
    public float pullSpeedThreshold = 0.4f;
    [Tooltip("算一次之後,兩手速度都要降到門檻的這個比例以下才能再算下一次")]
    [Range(0f, 1f)] public float pullRearmRatio = 0.5f;
    [Tooltip("速度平滑(秒)")]
    [Min(0f)] public float velocitySmoothSeconds = 0.05f;

    [Header("握拳")]
    [Tooltip("四指每根的彎曲角度(掌骨→近節→中節→遠節→指尖,相鄰兩段夾角加總)到這個值 = 握拳 1")]
    public float fullCurlDegrees = 230f;

    [Header("上半身追蹤")]
    public bool requestHighFidelity = true;

    [Header("紀錄")]
    public bool recording;
    [Tooltip("目前在做哪一項測試(a~f),寫進 CSV 的 marker 欄")]
    public string marker = "";

    // ---- 給 HUD 讀 ----
    public readonly HandData left = new HandData(), right = new HandData();
    public int PullCount { get; private set; }
    public bool PullArmed { get; private set; } = true;
    public bool BodyPermission { get; private set; }
    public bool BodyRunning { get; private set; }
    public float BodyConfidence { get; private set; }
    public string BodyCalibration { get; private set; } = "-";
    public bool FidelityRequestOk { get; private set; }
    public string LogPath { get; private set; }
    public int RowsWritten { get; private set; }
    public float HeadHeight { get; private set; }

    public class HandData
    {
        public bool tracked, highConfidence, inferred, wristValid;
        public string confidence = "-";
        public Vector3 wristTs;           // TrackingSpace 座標
        public float heightFromHead, heightFromFloor;
        public readonly float[] pinch = new float[5];
        public readonly bool[] pinching = new bool[5];
        public bool anyPinch;             // 食指~小指任何一指判定捏合
        public readonly float[] curl = new float[4];   // 食指、中指、無名指、小指(度)
        public float fist01;
        public float backSpeed;           // 沿頭部前方往後的速度(公尺/秒,往後為正)
        public bool elbowValid;
        public float elbowLiftDeg;        // 上臂相對軀幹往下方向的角度(ElbowTracker 的算法,膨脹量測用)
        public float elbowFlexDeg;        // 手肘彎曲角度(上臂和前臂夾角,180 = 打直)
        public Vector3 elbowTs;
        internal Vector3 lastWristWorld;
        internal bool hasLast;
    }

    StreamWriter log;
    readonly StringBuilder sb = new StringBuilder(1024);
    float nextFlush;
    bool permissionRequested;
    int bodyRetries;
    float nextBodyRetry;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static readonly OVRSkeleton.BoneId[][] FingerChains =
    {
        new[] { OVRSkeleton.BoneId.XRHand_IndexMetacarpal, OVRSkeleton.BoneId.XRHand_IndexProximal, OVRSkeleton.BoneId.XRHand_IndexIntermediate, OVRSkeleton.BoneId.XRHand_IndexDistal, OVRSkeleton.BoneId.XRHand_IndexTip },
        new[] { OVRSkeleton.BoneId.XRHand_MiddleMetacarpal, OVRSkeleton.BoneId.XRHand_MiddleProximal, OVRSkeleton.BoneId.XRHand_MiddleIntermediate, OVRSkeleton.BoneId.XRHand_MiddleDistal, OVRSkeleton.BoneId.XRHand_MiddleTip },
        new[] { OVRSkeleton.BoneId.XRHand_RingMetacarpal, OVRSkeleton.BoneId.XRHand_RingProximal, OVRSkeleton.BoneId.XRHand_RingIntermediate, OVRSkeleton.BoneId.XRHand_RingDistal, OVRSkeleton.BoneId.XRHand_RingTip },
        new[] { OVRSkeleton.BoneId.XRHand_LittleMetacarpal, OVRSkeleton.BoneId.XRHand_LittleProximal, OVRSkeleton.BoneId.XRHand_LittleIntermediate, OVRSkeleton.BoneId.XRHand_LittleDistal, OVRSkeleton.BoneId.XRHand_LittleTip },
    };

    public bool WideMotionMode
    {
        get => manager != null && manager.wideMotionModeHandPosesEnabled;
        set { if (manager != null) manager.wideMotionModeHandPosesEnabled = value; }
    }

    void Start()
    {
        if (rig == null) rig = FindFirstObjectByType<OVRCameraRig>();
        if (manager == null) manager = FindFirstObjectByType<OVRManager>();
        if (manager != null && (manager.SimultaneousHandsAndControllersEnabled || manager.launchSimultaneousHandsControllersOnStartup))
            Debug.LogWarning("[HandProbe] OVRManager 開著手和手把同時追蹤(Multimodal),上半身追蹤和 Wide Motion Mode 不能一起用", this);
    }

    void Update()
    {
        UpdateBody();
        var head = rig != null ? rig.centerEyeAnchor : null;
        var ts = rig != null ? rig.trackingSpace : null;
        if (head == null || ts == null) return;
        HeadHeight = ts.InverseTransformPoint(head.position).y;

        Vector3 back = -Vector3.ProjectOnPlane(head.forward, ts.up).normalized;
        UpdateHand(left, leftHand, leftSkeleton, head, ts, back);
        UpdateHand(right, rightHand, rightSkeleton, head, ts, back);
        UpdatePull();
        WriteRow();
    }

    // ---------- 手 ----------

    void UpdateHand(HandData d, OVRHand hand, OVRSkeleton sk, Transform head, Transform ts, Vector3 back)
    {
        d.tracked = hand != null && hand.IsTracked;
        d.highConfidence = hand != null && hand.IsDataHighConfidence;
        d.confidence = hand != null ? hand.HandConfidence.ToString() : "-";
        d.inferred = hand != null && hand.PoseSourceInferred;
        d.anyPinch = false;
        for (int f = 0; f < 5; f++)
        {
            var finger = (OVRHand.HandFinger)f;
            d.pinch[f] = hand != null ? hand.GetFingerPinchStrength(finger) : 0f;
            d.pinching[f] = hand != null && hand.GetFingerIsPinching(finger);
            if (f > 0 && d.pinching[f]) d.anyPinch = true;
        }

        Transform wrist = Bone(sk, OVRSkeleton.BoneId.XRHand_Wrist);
        d.wristValid = d.tracked && wrist != null;
        if (!d.wristValid) { d.backSpeed = 0f; d.hasLast = false; d.fist01 = 0f; return; }

        Vector3 w = wrist.position;
        d.wristTs = ts.InverseTransformPoint(w);
        d.heightFromFloor = d.wristTs.y;
        d.heightFromHead = d.wristTs.y - ts.InverseTransformPoint(head.position).y;

        float dt = Time.deltaTime;
        if (d.hasLast && dt > 0f)
        {
            float v = Vector3.Dot((w - d.lastWristWorld) / dt, back) / Mathf.Max(0.0001f, ts.lossyScale.x);
            float k = velocitySmoothSeconds <= 0f ? 1f : 1f - Mathf.Exp(-dt / velocitySmoothSeconds);
            d.backSpeed = Mathf.Lerp(d.backSpeed, v, k);
        }
        d.lastWristWorld = w;
        d.hasLast = true;

        float sum = 0f;
        for (int f = 0; f < 4; f++)
        {
            d.curl[f] = Curl(sk, FingerChains[f]);
            sum += Mathf.Clamp01(d.curl[f] / Mathf.Max(1f, fullCurlDegrees));
        }
        d.fist01 = sum / 4f;
    }

    static float Curl(OVRSkeleton sk, OVRSkeleton.BoneId[] chain)
    {
        float total = 0f;
        Vector3 prev = Vector3.zero;
        for (int i = 0; i < chain.Length - 1; i++)
        {
            var a = Bone(sk, chain[i]);
            var b = Bone(sk, chain[i + 1]);
            if (a == null || b == null) return 0f;
            Vector3 dir = b.position - a.position;
            if (i > 0) total += Vector3.Angle(prev, dir);
            prev = dir;
        }
        return total;
    }

    static Transform Bone(OVRSkeleton sk, OVRSkeleton.BoneId id)
    {
        if (sk == null || !sk.IsInitialized || sk.Bones == null) return null;
        foreach (var b in sk.Bones) if (b.Id == id) return b.Transform;
        return null;
    }

    // ---------- 雙手往後拉 ----------

    void UpdatePull()
    {
        bool bothValid = left.wristValid && right.wristValid;
        float minSpeed = bothValid ? Mathf.Min(left.backSpeed, right.backSpeed) : 0f;
        float maxSpeed = bothValid ? Mathf.Max(left.backSpeed, right.backSpeed) : 0f;
        if (PullArmed)
        {
            if (bothValid && minSpeed > pullSpeedThreshold)
            {
                PullCount++;
                PullArmed = false;
                Debug.Log($"[HandProbe] 雙手往後拉 第 {PullCount} 次(左 {left.backSpeed:F2} 右 {right.backSpeed:F2} m/s)");
            }
        }
        else if (maxSpeed < pullSpeedThreshold * pullRearmRatio) PullArmed = true;
    }

    public void ResetPullCount() { PullCount = 0; PullArmed = true; }

    // ---------- 上半身追蹤 ----------

    void UpdateBody()
    {
        if (body == null) return;
        BodyPermission = OVRPermissionsRequester.IsPermissionGranted(OVRPermissionsRequester.Permission.BodyTracking);
        if (!BodyPermission)
        {
            if (!permissionRequested)
            {
                permissionRequested = true;
                OVRPermissionsRequester.Request(new[] { OVRPermissionsRequester.Permission.BodyTracking });
            }
            BodyRunning = false;
            left.elbowValid = right.elbowValid = false;
            return;
        }
        if (!body.gameObject.activeSelf)
        {
            body.gameObject.SetActive(true);
            if (requestHighFidelity) FidelityRequestOk = OVRPlugin.RequestBodyTrackingFidelity(OVRPlugin.BodyTrackingFidelity2.High);
        }
        // OVRBody 啟動失敗會把自己關掉,隔幾秒重試(照 ElbowTracker)
        if (!body.enabled && bodyRetries < 5 && Time.unscaledTime >= nextBodyRetry)
        {
            bodyRetries++;
            nextBodyRetry = Time.unscaledTime + 3f;
            body.enabled = true;
        }
        BodyRunning = body.isActiveAndEnabled;
        var maybe = BodyRunning ? body.BodyState : null;
        if (!maybe.HasValue) { left.elbowValid = right.elbowValid = false; return; }

        var s = maybe.Value;
        BodyConfidence = s.Confidence;
        BodyCalibration = s.CalibrationStatus.ToString();
        var j = s.JointLocations;
        Elbow(left, j, OVRPlugin.BoneId.Body_LeftArmUpper, OVRPlugin.BoneId.Body_LeftArmLower, OVRPlugin.BoneId.Body_LeftHandWrist);
        Elbow(right, j, OVRPlugin.BoneId.Body_RightArmUpper, OVRPlugin.BoneId.Body_RightArmLower, OVRPlugin.BoneId.Body_RightHandWrist);
    }

    static void Elbow(HandData d, OVRPlugin.BodyJointLocation[] j, OVRPlugin.BoneId upper, OVRPlugin.BoneId lower, OVRPlugin.BoneId wrist)
    {
        d.elbowValid = Ok(j, OVRPlugin.BoneId.Body_Hips) && Ok(j, OVRPlugin.BoneId.Body_Chest) && Ok(j, upper) && Ok(j, lower) && Ok(j, wrist);
        if (!d.elbowValid) return;
        Vector3 down = P(j, OVRPlugin.BoneId.Body_Hips) - P(j, OVRPlugin.BoneId.Body_Chest);
        Vector3 u = P(j, upper), l = P(j, lower), w = P(j, wrist);
        d.elbowTs = l;
        d.elbowLiftDeg = Vector3.Angle(l - u, down);
        d.elbowFlexDeg = Vector3.Angle(u - l, w - l);
    }

    static bool Ok(OVRPlugin.BodyJointLocation[] j, OVRPlugin.BoneId id)
    {
        int i = (int)id;
        return j != null && i < j.Length && j[i].PositionValid;
    }

    static Vector3 P(OVRPlugin.BodyJointLocation[] j, OVRPlugin.BoneId id) => j[(int)id].Pose.Position.FromFlippedZVector3f();

    // ---------- CSV ----------

    public void SetRecording(bool on)
    {
        if (on == recording && (!on || log != null)) return;
        recording = on;
        if (on) OpenLog(); else CloseLog();
    }

    void OpenLog()
    {
        CloseLog();
        string dir = Path.Combine(Application.persistentDataPath, "HandProbe");
        Directory.CreateDirectory(dir);
        LogPath = Path.Combine(dir, $"handprobe_{System.DateTime.Now:yyyyMMdd_HHmmss}.csv");
        log = new StreamWriter(LogPath, false, new UTF8Encoding(false), 65536);
        sb.Clear();
        sb.Append("time,frame,marker,wmm,head_y,pull_count,pull_armed,body_perm,body_running,body_conf,body_calib");
        foreach (var side in new[] { "L", "R" })
            sb.Append($",{side}_tracked,{side}_conf,{side}_high,{side}_inferred,{side}_wrist_valid,{side}_x,{side}_y,{side}_z,{side}_h_floor,{side}_h_head" +
                      $",{side}_pinch_thumb,{side}_pinch_index,{side}_pinch_middle,{side}_pinch_ring,{side}_pinch_little" +
                      $",{side}_is_pinch_index,{side}_is_pinch_middle,{side}_is_pinch_ring,{side}_is_pinch_little,{side}_any_pinch" +
                      $",{side}_curl_index,{side}_curl_middle,{side}_curl_ring,{side}_curl_little,{side}_fist" +
                      $",{side}_back_speed,{side}_elbow_valid,{side}_elbow_lift,{side}_elbow_flex,{side}_elbow_x,{side}_elbow_y,{side}_elbow_z");
        log.WriteLine(sb.ToString());
        RowsWritten = 0;
        nextFlush = Time.unscaledTime + 2f;
        Debug.Log("[HandProbe] 開始錄製 " + LogPath);
    }

    void CloseLog()
    {
        if (log == null) return;
        log.Flush();
        log.Dispose();
        log = null;
        Debug.Log($"[HandProbe] 停止錄製,{RowsWritten} 行 → {LogPath}");
    }

    void WriteRow()
    {
        if (!recording || log == null) return;
        sb.Clear();
        sb.Append(F(Time.time, "F4")).Append(',').Append(Time.frameCount).Append(',').Append(marker).Append(',')
          .Append(WideMotionMode ? 1 : 0).Append(',').Append(F(HeadHeight)).Append(',').Append(PullCount).Append(',')
          .Append(PullArmed ? 1 : 0).Append(',').Append(BodyPermission ? 1 : 0).Append(',').Append(BodyRunning ? 1 : 0).Append(',')
          .Append(F(BodyConfidence)).Append(',').Append(BodyCalibration);
        AppendHand(left);
        AppendHand(right);
        log.WriteLine(sb.ToString());
        RowsWritten++;
        if (Time.unscaledTime >= nextFlush) { log.Flush(); nextFlush = Time.unscaledTime + 2f; }
    }

    void AppendHand(HandData d)
    {
        sb.Append(',').Append(d.tracked ? 1 : 0).Append(',').Append(d.confidence).Append(',').Append(d.highConfidence ? 1 : 0)
          .Append(',').Append(d.inferred ? 1 : 0).Append(',').Append(d.wristValid ? 1 : 0)
          .Append(',').Append(F(d.wristTs.x)).Append(',').Append(F(d.wristTs.y)).Append(',').Append(F(d.wristTs.z))
          .Append(',').Append(F(d.heightFromFloor)).Append(',').Append(F(d.heightFromHead));
        for (int f = 0; f < 5; f++) sb.Append(',').Append(F(d.pinch[f]));
        for (int f = 1; f < 5; f++) sb.Append(',').Append(d.pinching[f] ? 1 : 0);
        sb.Append(',').Append(d.anyPinch ? 1 : 0);
        for (int f = 0; f < 4; f++) sb.Append(',').Append(F(d.curl[f], "F1"));
        sb.Append(',').Append(F(d.fist01)).Append(',').Append(F(d.backSpeed))
          .Append(',').Append(d.elbowValid ? 1 : 0).Append(',').Append(F(d.elbowLiftDeg, "F1")).Append(',').Append(F(d.elbowFlexDeg, "F1"))
          .Append(',').Append(F(d.elbowTs.x)).Append(',').Append(F(d.elbowTs.y)).Append(',').Append(F(d.elbowTs.z));
    }

    static string F(float v, string fmt = "F3") => v.ToString(fmt, Inv);

    void OnDisable() { CloseLog(); }
    void OnApplicationPause(bool paused) { if (paused && log != null) log.Flush(); }
}
