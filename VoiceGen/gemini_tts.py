#!/usr/bin/env python3
"""用 Gemini TTS 把每一句台詞產生成 wav,每句可以有自己的語氣(gemini_styles.csv)。

只用 Python 內建模組。

準備:
    AI Studio 左下角鑰匙圖示 → Get API key → 建立金鑰。
    Windows PowerShell:  $env:GEMINI_API_KEY="你的金鑰"
    macOS / Linux:       export GEMINI_API_KEY=你的金鑰

在 Unity 專案根目錄執行:
    python VoiceGen/gemini_tts.py --dry                      # 只印出每句怎麼念、什麼語氣
    python VoiceGen/gemini_tts.py --try 3                    # 先做 3 句
    python VoiceGen/gemini_tts.py --only HeronLevel_warningLine --takes 3
                                                             # 同一句做 3 個版本到 VoiceGen/takes/ 挑
    python VoiceGen/gemini_tts.py                            # 全部(沒變的跳過)
    python VoiceGen/gemini_tts.py --voice Kore               # 換聲音(會全部重做)

檔案:
    voice_lines.csv     Unity「1. 收集台詞」產生的字幕文字(不要手改)
    gemini_styles.csv   每句的演法:speak = 實際要念的文字(可以加 <gasp> <short pause> 等標籤,空的 = 照字幕),
                        style = 語氣說明(短短一句就好)
輸出:Assets/Audio/Voice/Clips/<id>.wav(24 kHz 單聲道),會蓋掉 Azure 產生的同名檔。
"""
import argparse
import base64
import csv
import hashlib
import json
import os
import struct
import sys
import time
import urllib.error
import urllib.request
import wave

MODEL = "gemini-3.8-flash-tts"
DEFAULT_VOICE = "Sami"   # AI Studio 試聽喜歡哪個聲音就改成那個名字
# 每句 style 前面都會加上這段角色設定。要短:官方建議 style 只做微調
PERSONA = "An AI mission guide on a spaceship"
ENDPOINT = "https://generativelanguage.googleapis.com/v1beta/interactions"

SUBSTITUTIONS = {
    # "Nova7": "Nova 7",
}
PUNCT = "，。！？、；：,.!?;:…—>"


def to_speech(text: str) -> str:
    for a, b in SUBSTITUTIONS.items():
        text = text.replace(a, b)
    return join_lines(text)


def join_lines(text: str) -> str:
    """\\n 和全形空白變成逗號停頓(句尾已經有標點就不加)"""
    out = []
    for part in text.replace("　", "\\n").split("\\n"):
        part = part.strip()
        if not part:
            continue
        if out and out[-1][-1] not in PUNCT:
            out[-1] += "，"
        out.append(part)
    return "".join(out)


def build_body(text, style, voice):
    content = {"type": "text", "text": text}
    if style:
        content["annotations"] = [{"type": "speech_metadata", "style": style}]
    return {
        "model": MODEL,
        "input": [{"type": "user_input", "content": [content]}],
        "response_format": {"type": "audio"},
        "generation_config": {"speech_config": [{"voice": voice}]},
    }


def find_audio(obj):
    """回應裡找第一個 type=audio 且有 data 的項目(steps[].content[].data)"""
    if isinstance(obj, dict):
        if obj.get("type") == "audio" and isinstance(obj.get("data"), str):
            return obj["data"]
        for v in obj.values():
            r = find_audio(v)
            if r:
                return r
    elif isinstance(obj, list):
        for v in obj:
            r = find_audio(v)
            if r:
                return r
    return None


def synthesize(body, key):
    req = urllib.request.Request(
        ENDPOINT,
        data=json.dumps(body, ensure_ascii=False).encode("utf-8"),
        headers={"x-goog-api-key": key, "Content-Type": "application/json"},
        method="POST",
    )
    for attempt in range(6):
        try:
            with urllib.request.urlopen(req, timeout=120) as r:
                resp = json.loads(r.read().decode("utf-8"))
            data = find_audio(resp)
            if not data:
                raise RuntimeError("回應裡沒有音訊:" + json.dumps(resp, ensure_ascii=False)[:400])
            return base64.b64decode(data)
        except urllib.error.HTTPError as e:
            detail = e.read().decode("utf-8", "replace")[:400]
            if e.code in (429, 500, 503) and attempt < 5:  # 太快或伺服器忙,等一下再試
                wait = 5 * (attempt + 1)
                print(f"    HTTP {e.code},{wait} 秒後重試…")
                time.sleep(wait)
                continue
            raise RuntimeError(f"HTTP {e.code} {e.reason} {detail}") from None
    raise RuntimeError("重試太多次")


def write_wav(path, audio):
    if audio[:4] == b"RIFF":
        with open(path, "wb") as f:
            f.write(audio)
        return
    # 沒有檔頭 = 原始 PCM(24 kHz、單聲道、16-bit)
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(24000)
        w.writeframes(audio)


def wav_seconds(path):
    with wave.open(path, "rb") as w:
        return w.getnframes() / float(w.getframerate())


def sync_styles(path, lines, styles):
    """讓 gemini_styles.csv 的 subtitle 欄跟字幕一致,並補上新的句子(只給人對照,腳本不讀 subtitle)"""
    changed = False
    for r in lines:
        sub = join_lines(r["text"])
        s = styles.get(r["id"])
        if s is None:
            styles[r["id"]] = {"id": r["id"], "subtitle": sub, "style": "", "speak": ""}
            print(f"gemini_styles.csv 新增一句:{r['id']}(還沒寫語氣)")
            changed = True
        elif s.get("subtitle") != sub:
            if s.get("subtitle"):
                print(f"字幕改過:{r['id']}  →  {sub}" + ("(speak 欄有填,記得一起改)" if (s.get("speak") or "").strip() else ""))
            s["subtitle"] = sub
            changed = True
    if not changed:
        return
    order = [r["id"] for r in lines] + [i for i in styles if i not in {r["id"] for r in lines}]
    try:
        with open(path, "w", encoding="utf-8-sig", newline="") as f:
            w = csv.writer(f)
            w.writerow(["id", "subtitle", "style", "speak"])
            for i in order:
                s = styles[i]
                w.writerow([i, s.get("subtitle", ""), s.get("style", ""), s.get("speak", "")])
    except PermissionError:
        print("提醒:gemini_styles.csv 正在 Excel 裡開著,沒辦法更新 subtitle 欄(不影響產生語音)")


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    root = os.path.dirname(here)
    ap = argparse.ArgumentParser(description="Gemini TTS → Assets/Audio/Voice/Clips/*.wav")
    ap.add_argument("--lines", default=os.path.join(here, "voice_lines.csv"))
    ap.add_argument("--styles", default=os.path.join(here, "gemini_styles.csv"))
    ap.add_argument("--out", default=os.path.join(root, "Assets", "Audio", "Voice", "Clips"))
    ap.add_argument("--voice", default=DEFAULT_VOICE)
    ap.add_argument("--only", nargs="*", help="只做這些 id")
    ap.add_argument("--try", dest="trial", type=int, default=0, help="只做前 N 句")
    ap.add_argument("--takes", type=int, default=0, help="每句做 N 個版本到 VoiceGen/takes/ 讓你挑,不放進 Clips")
    ap.add_argument("--force", action="store_true", help="沒變也重做")
    ap.add_argument("--no-persona", action="store_true", help="style 前面不加角色設定")
    ap.add_argument("--dry", action="store_true", help="只印出來,不呼叫 API")
    args = ap.parse_args()

    key = os.environ.get("GEMINI_API_KEY", "")
    if not args.dry and not key:
        sys.exit("請先設定環境變數 GEMINI_API_KEY(見檔案開頭說明)")

    with open(args.lines, encoding="utf-8-sig", newline="") as f:
        lines = [r for r in csv.DictReader(f) if r.get("id")]
    styles = {}
    if os.path.exists(args.styles):
        with open(args.styles, encoding="utf-8-sig", newline="") as f:
            styles = {r["id"]: r for r in csv.DictReader(f) if r.get("id")}
    sync_styles(args.styles, lines, styles)
    no_style = [r["id"] for r in lines if not (styles.get(r["id"], {}).get("style") or "").strip()]
    if no_style:
        print("提醒:這些句子在 gemini_styles.csv 還沒寫語氣,只用角色設定:")
        for i in no_style:
            print("  " + i)

    if args.only:
        wanted = set(args.only)
        lines = [r for r in lines if r["id"] in wanted]
    if args.trial:
        lines = lines[: args.trial]

    takes_dir = os.path.join(here, "takes")
    os.makedirs(args.takes and takes_dir or args.out, exist_ok=True)
    manifest_path = os.path.join(here, ".gemini_manifest.json")
    manifest = {}
    if os.path.exists(manifest_path):
        with open(manifest_path, encoding="utf-8") as f:
            manifest = json.load(f)

    made = skipped = failed = 0
    too_long = []
    for r in lines:
        rid = r["id"]
        s = styles.get(rid, {})
        speak = to_speech((s.get("speak") or "").strip() or r["text"])
        line_style = (s.get("style") or "").strip()
        style = line_style if args.no_persona else ". ".join(x.rstrip(".") for x in (PERSONA, line_style) if x)
        body = build_body(speak, style, args.voice)

        if args.dry:
            print(f"{rid}\n    念:{speak}\n    語氣:{style}")
            continue

        if args.takes:
            for t in range(1, args.takes + 1):
                path = os.path.join(takes_dir, f"{rid}_t{t}.wav")
                try:
                    write_wav(path, synthesize(body, key))
                    print(f"  {rid} 版本{t}  {wav_seconds(path):.1f}s")
                    made += 1
                except Exception as e:  # noqa: BLE001
                    print(f"  失敗 {rid} 版本{t}: {e}")
                    failed += 1
            continue

        digest = hashlib.sha1(json.dumps(body, ensure_ascii=False, sort_keys=True).encode("utf-8")).hexdigest()
        path = os.path.join(args.out, rid + ".wav")
        if not args.force and manifest.get(rid) == digest and os.path.exists(path):
            skipped += 1
        else:
            try:
                write_wav(path, synthesize(body, key))
                manifest[rid] = digest
                with open(manifest_path, "w", encoding="utf-8") as f:
                    json.dump(manifest, f, ensure_ascii=False, indent=1)
                made += 1
                print(f"  產生 {rid}  {wav_seconds(path):.1f}s  {speak}")
            except Exception as e:  # noqa: BLE001
                failed += 1
                print(f"  失敗 {rid}: {e}")
                continue

        try:
            secs = float(r.get("seconds") or 0)
        except ValueError:
            secs = 0
        if secs > 0 and os.path.exists(path):
            length = wav_seconds(path)
            if length > secs + 0.05:
                too_long.append((rid, length, secs, speak))

    if args.dry:
        return
    print(f"\n產生 {made}、沒變跳過 {skipped}、失敗 {failed}")
    if args.takes:
        print(f"版本放在 {takes_dir}。挑好的那個改名成 <id>.wav 放進 Clips(或用 --only 重做到 Clips)。")
        return
    if too_long:
        print("\n語音比顯示時間長(會被切掉:縮短台詞、在 style 寫「語速很快」,或加長秒數):")
        for rid, length, secs, text in too_long:
            print(f"  {rid}: {length:.1f}s > {secs:.1f}s  {text}")
    print("\n下一步:回 Unity 執行 LizardBase/語音/2. 連結語音檔")


if __name__ == "__main__":
    main()
