#!/usr/bin/env python3
"""用 Azure 語音服務把 voice_lines.csv 的每一句產生成 wav。

只用 Python 內建模組,不用 pip 安裝任何東西。

準備:
    Azure 入口網站建立「語音服務 (Speech)」資源,複製金鑰和區域(例如 eastasia)。
    Windows PowerShell:
        $env:AZURE_SPEECH_KEY="你的金鑰"
        $env:AZURE_SPEECH_REGION="eastasia"
    macOS / Linux:
        export AZURE_SPEECH_KEY=你的金鑰
        export AZURE_SPEECH_REGION=eastasia

在 Unity 專案根目錄執行:
    python VoiceGen/azure_tts.py --try 3          # 先試聽前 3 句
    python VoiceGen/azure_tts.py                  # 產生全部(已經產生過、內容沒變的會跳過)
    python VoiceGen/azure_tts.py --only HeronLevel_warningLine HeronLevel_freezeLine
    python VoiceGen/azure_tts.py --force          # 全部重做
    python VoiceGen/azure_tts.py --english --try 3   # 英文配音:念 gemini_styles.csv 的 speak 欄

輸出:Assets/Audio/Voice/Clips/<id>.wav(單聲道 24 kHz 16-bit)。
Unity 會依 VoiceClipImport 自動壓成 Vorbis。之後在 Unity 執行 LizardBase/語音/2. 連結語音檔。

為什麼是 wav 不是 ogg:Azure 的 ogg 是 Opus 編碼,Unity 只吃 Vorbis 的 ogg,匯入會失敗。
"""
import argparse
import csv
import hashlib
import json
import os
import re
import sys
import time
import urllib.error
import urllib.request
import wave
from xml.sax.saxutils import escape

DEFAULT_VOICE = "zh-TW-HsiaoChenNeural"
# --english 時的預設聲音:HD 語音會自己從文字判斷情緒(不支援 rate / pitch)
DEFAULT_VOICE_EN = "en-US-Ava:DragonHDLatestNeural"
OUTPUT_FORMAT = "riff-24khz-16bit-mono-pcm"

# 念錯的字在這裡換成念得對的寫法(只影響語音,不影響字幕)。先試聽再加。
# 例如 Nova7 如果被念成「諾瓦七」以外的讀法,可以改成 "Nova 7" 或「諾瓦七」。
SUBSTITUTIONS = {
    # "Nova7": "Nova 7",
}

PUNCT = "，。！？、；：,.!?;:…—"


def speech_text(text: str) -> str:
    """CSV 的台詞 → 要念的文字:\\n 和全形空白變成停頓。"""
    for a, b in SUBSTITUTIONS.items():
        text = text.replace(a, b)
    out = []
    for part in text.replace("　", "\\n").split("\\n"):
        part = part.strip()
        if not part:
            continue
        if out and out[-1][-1] not in PUNCT:
            out[-1] += "，"
        out.append(part)
    return "".join(out)


TAG_RE = re.compile(r"<\s*([a-zA-Z ]+?)\s*>")


def english_ssml_body(text: str) -> str:
    """gemini_styles.csv 的英文 speak:<short pause>/<long pause> 換成停頓,其他 Gemini 標籤(<gasp> 等)拿掉"""
    out, pos = [], 0
    for m in TAG_RE.finditer(text):
        out.append(escape(text[pos:m.start()]))
        tag = m.group(1).strip().lower()
        if tag == "short pause":
            out.append('<break time="400ms"/>')
        elif tag == "long pause":
            out.append('<break time="900ms"/>')
        pos = m.end()
    out.append(escape(text[pos:]))
    return re.sub(r"\s{2,}", " ", "".join(out)).strip()


def build_ssml(text: str, voice: str, rate: str, pitch: str, english: bool = False, style: str = "") -> str:
    hd = ":DragonHD" in voice
    body = english_ssml_body(text) if english else escape(speech_text(text))
    attrs = ""
    if rate and not hd:
        attrs += f' rate="{escape(rate)}"'
    if pitch and not hd:
        attrs += f' pitch="{escape(pitch)}"'
    if attrs:
        body = f"<prosody{attrs}>{body}</prosody>"
    if style:
        body = f'<mstts:express-as style="{escape(style)}">{body}</mstts:express-as>'
    lang = "en-US" if english else "zh-TW"
    return (
        '<speak version="1.0" xmlns="http://www.w3.org/2001/10/synthesis" '
        f'xmlns:mstts="https://www.w3.org/2001/mstts" xml:lang="{lang}">'
        f'<voice name="{escape(voice)}">{body}</voice></speak>'
    )


def synthesize(ssml: str, key: str, region: str) -> bytes:
    url = f"https://{region}.tts.speech.microsoft.com/cognitiveservices/v1"
    req = urllib.request.Request(
        url,
        data=ssml.encode("utf-8"),
        headers={
            "Ocp-Apim-Subscription-Key": key,
            "Content-Type": "application/ssml+xml",
            "X-Microsoft-OutputFormat": OUTPUT_FORMAT,
            "User-Agent": "LizardBase-VoiceGen",
        },
        method="POST",
    )
    for attempt in range(5):
        try:
            with urllib.request.urlopen(req, timeout=60) as r:
                return r.read()
        except urllib.error.HTTPError as e:
            if e.code == 429 and attempt < 4:  # 免費方案每秒有上限,等一下再試
                time.sleep(2 * (attempt + 1))
                continue
            detail = e.read().decode("utf-8", "replace")[:300]
            raise RuntimeError(f"HTTP {e.code} {e.reason} {detail}") from None
    raise RuntimeError("重試太多次")


def wav_seconds(path: str) -> float:
    with wave.open(path, "rb") as w:
        return w.getnframes() / float(w.getframerate())


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    root = os.path.dirname(here)
    ap = argparse.ArgumentParser(description="Azure TTS → Assets/Audio/Voice/Clips/*.wav")
    ap.add_argument("--csv", default=os.path.join(here, "voice_lines.csv"))
    ap.add_argument("--out", default=os.path.join(root, "Assets", "Audio", "Voice", "Clips"))
    ap.add_argument("--voice", default=None, help="CSV 的 voice 欄空白時用這個聲音")
    ap.add_argument("--english", action="store_true",
                    help="念 gemini_styles.csv 的英文 speak 欄(有 azure_style 欄就套用),預設聲音 " + DEFAULT_VOICE_EN)
    ap.add_argument("--styles", default=os.path.join(here, "gemini_styles.csv"))
    ap.add_argument("--only", nargs="*", help="只做這些 id")
    ap.add_argument("--try", dest="trial", type=int, default=0, help="只做前 N 句(試聽用)")
    ap.add_argument("--force", action="store_true", help="內容沒變也重做")
    ap.add_argument("--dry", action="store_true", help="只印出要念的文字,不呼叫 Azure")
    args = ap.parse_args()

    key = os.environ.get("AZURE_SPEECH_KEY", "")
    region = os.environ.get("AZURE_SPEECH_REGION", "")
    if not args.dry and (not key or not region):
        sys.exit("請先設定環境變數 AZURE_SPEECH_KEY 和 AZURE_SPEECH_REGION(見檔案開頭說明)")

    with open(args.csv, encoding="utf-8-sig", newline="") as f:
        rows = [r for r in csv.DictReader(f) if r.get("id")]
    if args.voice is None:
        args.voice = DEFAULT_VOICE_EN if args.english else DEFAULT_VOICE
    english = {}
    if args.english:
        with open(args.styles, encoding="utf-8-sig", newline="") as f:
            english = {r["id"]: r for r in csv.DictReader(f) if r.get("id")}
        missing = [r["id"] for r in rows if not (english.get(r["id"], {}).get("speak") or "").strip()]
        if missing:
            print("提醒:這些句子沒有英文 speak,跳過:" + ", ".join(missing))
        rows = [r for r in rows if r["id"] not in missing]

    if args.only:
        wanted = set(args.only)
        rows = [r for r in rows if r["id"] in wanted]
    if args.trial:
        rows = rows[: args.trial]

    os.makedirs(args.out, exist_ok=True)
    manifest_path = os.path.join(here, ".voice_manifest.json")
    manifest = {}
    if os.path.exists(manifest_path):
        with open(manifest_path, encoding="utf-8") as f:
            manifest = json.load(f)

    made = skipped = failed = 0
    too_long = []
    for r in rows:
        rid = r["id"]
        voice = (r.get("voice") or "").strip()
        rate = (r.get("rate") or "").strip()
        pitch = (r.get("pitch") or "").strip()
        if args.english:
            e = english[rid]
            text = e["speak"]
            if not voice.lower().startswith("en-"):
                voice = ""   # voice_lines.csv 裡寫的是中文聲音,英文模式不用
            ssml = build_ssml(text, voice or args.voice, rate, pitch, True, (e.get("azure_style") or "").strip())
        else:
            text = r["text"]
            ssml = build_ssml(text, voice or args.voice, rate, pitch)
        digest = hashlib.sha1(ssml.encode("utf-8")).hexdigest()
        path = os.path.join(args.out, rid + ".wav")

        if args.dry:
            print(f"{rid}: {text}\n    {ssml}")
            continue
        if not args.force and manifest.get(rid) == digest and os.path.exists(path):
            skipped += 1
        else:
            try:
                data = synthesize(ssml, key, region)
                with open(path, "wb") as f:
                    f.write(data)
                manifest[rid] = digest
                made += 1
                print(f"  產生 {rid}  {wav_seconds(path):.1f}s  {text}")
            except Exception as e:  # noqa: BLE001
                failed += 1
                print(f"  失敗 {rid}: {e}")
                continue
            with open(manifest_path, "w", encoding="utf-8") as f:
                json.dump(manifest, f, ensure_ascii=False, indent=1)

        try:
            secs = float(r.get("seconds") or 0)
        except ValueError:
            secs = 0
        if secs > 0 and os.path.exists(path):
            length = wav_seconds(path)
            if length > secs + 0.05:
                too_long.append((rid, length, secs, text))

    if args.dry:
        return
    print(f"\n產生 {made}、沒變跳過 {skipped}、失敗 {failed}")
    if too_long:
        print("\n語音比顯示時間長(會被切掉:縮短台詞、在 CSV 的 rate 欄加快,或加長秒數):")
        for rid, length, secs, text in too_long:
            print(f"  {rid}: {length:.1f}s > {secs:.1f}s  {text}")
    print("\n下一步:回 Unity 執行 LizardBase/語音/2. 連結語音檔")


if __name__ == "__main__":
    main()
