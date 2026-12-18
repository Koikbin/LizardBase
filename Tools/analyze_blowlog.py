"""吹龍麥克風偵測分析：讀 BlowMicDetector 的 blowlog_*.csv，用 mark 欄（你標的「真的在吹」）對照閘門，算準不準。

標記方式：
  頭盔：按住右手 B = BLOW（在吹）、右手 A = TILT（含著吹龍不吹）
  Editor：按住鍵盤 B = BLOW、T = TILT（要先點 Game 視窗）

用法：
  python Tools/analyze_blowlog.py                  # 分析最新一份（%USERPROFILE%/AppData/LocalLow/NOVA7/novaproject/BlowLogs）
  python Tools/analyze_blowlog.py 某個.csv         # 指定檔案
  python Tools/analyze_blowlog.py 某個資料夾        # 資料夾裡最新的 blowlog
  python Tools/analyze_blowlog.py 檔案 --segments  # 另外列出每一口吹的明細

算的東西：
  覆蓋率   標 BLOW 的時間裡，閘門開著的比例
  漏掉     標 BLOW 的一口，閘門從頭到尾都沒開
  反應時間 開始標 BLOW 到閘門打開
  關閉延遲 放開 BLOW 到閘門關掉
  誤開     閘門開了一段，但前後都沒有標 BLOW（容許範圍見 --lead / --grace）
  另外列出 BLOW / TILT / 沒標 三種情況下 hiDb、尖銳度、hi-lo 的分布，以及漏掉的時候是哪個條件沒過，方便調門檻。

注意：按下按鍵和真正開始吹之間有人的反應時間，反應時間差 0.1～0.2 秒是正常的。
"""
import argparse
import csv
import glob
import os
import sys

DEFAULT_DIR = os.path.join(os.path.expanduser("~"), "AppData", "LocalLow", "NOVA7", "novaproject", "BlowLogs")


def find_log(path):
    if path is None:
        path = DEFAULT_DIR
    if os.path.isdir(path):
        files = glob.glob(os.path.join(path, "blowlog_*.csv"))
        if not files:
            sys.exit(f"資料夾裡沒有 blowlog_*.csv：{path}")
        return max(files, key=os.path.getmtime)
    if not os.path.isfile(path):
        sys.exit(f"找不到檔案：{path}")
    return path


def fnum(s, default=None):
    try:
        return float(s)
    except (TypeError, ValueError):
        return default


def load(path):
    rows = []
    with open(path, encoding="utf-8-sig", newline="") as f:
        reader = csv.DictReader(f)
        has_gate = "gate" in (reader.fieldnames or [])
        for r in reader:
            t = fnum(r.get("t"))
            if t is None:
                continue
            g = r.get("gate") if has_gate else r.get("isBlowing")
            rows.append({
                "t": t,
                "hi": fnum(r.get("hiDb"), -120.0),
                "lo": fnum(r.get("loDb"), -120.0),
                "tonal": fnum(r.get("tonalDb"), 0.0),
                "thr": fnum(r.get("thresholdDb"), -55.0),
                "floor": fnum(r.get("noiseFloorDb"), -120.0),
                "gate": (g or "").strip() == "1",
                "mark": (r.get("mark") or "").strip().upper(),
            })
    return rows, has_gate


def segments(rows, pred, merge_gap=0.1):
    """連續符合 pred 的時間段 [(開始, 結束)]，中間斷不到 merge_gap 秒的接起來。"""
    segs = []
    start = None
    last = None
    for r in rows:
        if pred(r):
            if start is None:
                start = r["t"]
            elif last is not None and r["t"] - last > merge_gap:
                segs.append((start, last))
                start = r["t"]
            last = r["t"]
        elif start is not None and last is not None and r["t"] - last > merge_gap:
            segs.append((start, last))
            start = None
            last = None
    if start is not None:
        segs.append((start, last))
    return segs


def pct(values, p):
    if not values:
        return None
    v = sorted(values)
    k = (len(v) - 1) * p
    i = int(k)
    j = min(i + 1, len(v) - 1)
    return v[i] + (v[j] - v[i]) * (k - i)


def fmt(x, nd=1):
    return "-" if x is None else f"{x:.{nd}f}"


def main():
    ap = argparse.ArgumentParser(description="吹龍麥克風偵測分析")
    ap.add_argument("path", nargs="?", help="blowlog_*.csv 或資料夾（預設 = 最新一份）")
    ap.add_argument("--lead", type=float, default=0.3, help="閘門比 BLOW 標記早開幾秒內不算誤開（預設 0.3）")
    ap.add_argument("--grace", type=float, default=0.5, help="放開 BLOW 後幾秒內閘門還開著不算誤開（預設 0.5，偵測本身 release 0.3）")
    ap.add_argument("--tonal", type=float, default=25.0, help="開閘門的尖銳度門檻，用來判斷漏掉的原因（預設 25，同 tonalThresholdDb）")
    ap.add_argument("--tonal-window", type=float, default=0.15, help="尖銳度取最近幾秒最大值（預設 0.15）")
    ap.add_argument("--ratio", type=float, default=0.0, help="hi-lo 門檻（預設 0，同 ratioDb）")
    ap.add_argument("--segments", action="store_true", help="列出每一口 BLOW 的明細")
    args = ap.parse_args()

    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass

    path = find_log(args.path)
    rows, has_gate = load(path)
    if len(rows) < 2:
        sys.exit("紀錄太短")

    # 尖銳度最近 tonal_window 秒的最大值（偵測器實際用的是這個）
    j = 0
    for i, r in enumerate(rows):
        while rows[j]["t"] < r["t"] - args.tonal_window:
            j += 1
        r["tonal_max"] = max(x["tonal"] for x in rows[j:i + 1])

    dur = rows[-1]["t"] - rows[0]["t"]
    dt = dur / max(1, len(rows) - 1)
    blow_segs = segments(rows, lambda r: r["mark"] == "BLOW")
    tilt_segs = segments(rows, lambda r: r["mark"] == "TILT")
    gate_segs = segments(rows, lambda r: r["gate"])

    print(f"檔案：{path}")
    print(f"長度 {dur:.1f} 秒，{len(rows)} 行（約每 {dt * 1000:.0f} ms 一行）")
    if not has_gate:
        print("（舊格式紀錄，沒有 gate 欄，用 isBlowing 代替；如果當時按了空白鍵模擬，會算進閘門）")
    print(f"標記：BLOW {len(blow_segs)} 口、TILT {len(tilt_segs)} 段；閘門開了 {len(gate_segs)} 次")
    if not blow_segs:
        print("\n沒有任何 BLOW 標記，算不出覆蓋率和漏掉。吹的時候要按住 B（Editor 鍵盤 B / 頭盔右手 B）。")

    # ── 每一口 BLOW ──
    blow_rows = [r for r in rows if r["mark"] == "BLOW"]
    covered = sum(1 for r in blow_rows if r["gate"])
    detail = []
    latencies = []
    release_lags = []
    missed = 0
    for (s, e) in blow_segs:
        seg_rows = [r for r in rows if s <= r["t"] <= e]
        n_on = sum(1 for r in seg_rows if r["gate"])
        first_on = next((r["t"] for r in seg_rows if r["gate"]), None)
        lat = None if first_on is None else first_on - s
        if first_on is None:
            missed += 1
        else:
            latencies.append(lat)
        # 放開後閘門多久關
        lag = None
        if seg_rows and seg_rows[-1]["gate"]:
            close_t = next((r["t"] for r in rows if r["t"] > e and not r["gate"]), None)
            if close_t is not None:
                lag = close_t - e
                release_lags.append(lag)
        cov = n_on / len(seg_rows) if seg_rows else 0.0
        detail.append((s, e, cov, lat, lag, max((r["hi"] for r in seg_rows), default=None),
                       max((r["tonal_max"] for r in seg_rows), default=None)))

    # ── 誤開：閘門開的這一段，前後 lead / grace 內沒有 BLOW ──
    false_opens = []
    for (s, e) in gate_segs:
        ok = any(bs - args.lead <= e and s <= be + args.grace for (bs, be) in blow_segs)
        if not ok:
            in_tilt = any(ts <= e and s <= te for (ts, te) in tilt_segs)
            seg_rows = [r for r in rows if s <= r["t"] <= e]
            false_opens.append((s, e, in_tilt,
                                max((r["hi"] for r in seg_rows), default=None),
                                max((r["tonal_max"] for r in seg_rows), default=None)))

    def near_blow(t):
        return any(bs - args.lead <= t <= be + args.grace for (bs, be) in blow_segs)

    idle_rows = [r for r in rows if r["mark"] == "" and not near_blow(r["t"])]
    tilt_rows = [r for r in rows if r["mark"] == "TILT"]

    print("\n══ 結果 ══")
    if blow_rows:
        print(f"覆蓋率（BLOW 時閘門開著）：{covered / len(blow_rows) * 100:.1f}%"
              f"（{covered * dt:.1f} / {len(blow_rows) * dt:.1f} 秒）")
        print(f"漏掉（整口都沒開）：{missed} / {len(blow_segs)} 口")
    if latencies:
        print(f"反應時間（開始 BLOW → 閘門開）：中位數 {pct(latencies, 0.5):.2f} 秒，"
              f"最慢 {max(latencies):.2f} 秒（含按鍵的人為誤差）")
    if release_lags:
        print(f"關閉延遲（放開 BLOW → 閘門關）：中位數 {pct(release_lags, 0.5):.2f} 秒，最慢 {max(release_lags):.2f} 秒")
    fo_time = sum(e - s + dt for (s, e, *_r) in false_opens)
    print(f"誤開：{len(false_opens)} 次，共 {fo_time:.1f} 秒"
          + (f"（其中 {sum(1 for f in false_opens if f[2])} 次在 TILT 含著不吹時）" if false_opens else ""))
    if idle_rows:
        print(f"沒標記時閘門開著：{sum(1 for r in idle_rows if r['gate']) / len(idle_rows) * 100:.1f}% 的時間")
    if tilt_rows:
        print(f"TILT 時閘門開著：{sum(1 for r in tilt_rows if r['gate']) / len(tilt_rows) * 100:.1f}% 的時間")

    if false_opens:
        print("\n誤開明細（時間 = blowlog 的 t 欄）：")
        for (s, e, in_tilt, hi, tm) in false_opens:
            print(f"  {s:7.2f}～{e:7.2f} 秒  {e - s + dt:4.2f} 秒  hi 最高 {fmt(hi)}  尖銳度最高 {fmt(tm)}"
                  + ("  [TILT]" if in_tilt else ""))

    if args.segments and detail:
        print("\n每一口 BLOW：")
        print("   開始     結束    長度  覆蓋率  反應   關閉延遲  hi最高  尖銳度最高")
        for (s, e, cov, lat, lag, hi, tm) in detail:
            print(f"  {s:7.2f}  {e:7.2f}  {e - s + dt:5.2f}  {cov * 100:5.0f}%  "
                  f"{'漏掉' if lat is None else f'{lat:4.2f}'}   {fmt(lag, 2):>6}   {fmt(hi):>6}  {fmt(tm):>6}")

    # ── 分布 ──
    def dist(name, rs):
        if not rs:
            return
        hi = [r["hi"] for r in rs]
        tm = [r["tonal_max"] for r in rs]
        d = [r["hi"] - r["lo"] for r in rs]
        print(f"  {name:4s} {len(rs) * dt:6.1f} 秒  hiDb {fmt(pct(hi, .1))} / {fmt(pct(hi, .5))} / {fmt(pct(hi, .9))}"
              f"   尖銳度 {fmt(pct(tm, .1))} / {fmt(pct(tm, .5))} / {fmt(pct(tm, .9))}"
              f"   hi-lo {fmt(pct(d, .1))} / {fmt(pct(d, .5))} / {fmt(pct(d, .9))}")

    print("\n數值分布（10% / 中位數 / 90%）：")
    dist("BLOW", blow_rows)
    dist("TILT", tilt_rows)
    dist("沒標", idle_rows)
    thr = [r["thr"] for r in rows]
    print(f"  開閘門門檻 thresholdDb 中位數 {fmt(pct(thr, .5))}（底噪中位數 {fmt(pct([r['floor'] for r in rows], .5))}）")

    # ── 漏掉的原因 ──
    miss_rows = [r for r in blow_rows if not r["gate"]]
    if miss_rows:
        n = len(miss_rows)
        c_hi = sum(1 for r in miss_rows if r["hi"] <= r["thr"])
        c_tonal = sum(1 for r in miss_rows if args.tonal > 0 and r["tonal_max"] <= args.tonal)
        c_ratio = sum(1 for r in miss_rows if r["hi"] - r["lo"] <= args.ratio)
        c_none = sum(1 for r in miss_rows if r["hi"] > r["thr"] and (args.tonal <= 0 or r["tonal_max"] > args.tonal)
                     and r["hi"] - r["lo"] > args.ratio)
        print(f"\nBLOW 但閘門沒開的 {n * dt:.1f} 秒，哪個條件沒過（可重複）：")
        print(f"  hiDb 不夠大（≤ 門檻）    {c_hi / n * 100:5.1f}%")
        print(f"  尖銳度不夠（≤ {args.tonal:g}）     {c_tonal / n * 100:5.1f}%")
        print(f"  hi-lo 不夠（≤ {args.ratio:g}）        {c_ratio / n * 100:5.1f}%")
        print(f"  三個都過（還在等 onset 0.1 秒、或卡住保護）{c_none / n * 100:5.1f}%")


if __name__ == "__main__":
    main()
