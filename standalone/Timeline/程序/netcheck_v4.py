"""Read-only comparison with the Japanese Apple song catalogue.

Only send short title queries. Never follow result links, persist responses,
change the caller's entries or treat a release credit as proof of originality.
"""
import json
import re
import time
import unicodedata
import urllib.error
import urllib.parse
import urllib.request
from difflib import SequenceMatcher


def _key(s):
    s = unicodedata.normalize("NFKC", s).casefold()
    return "".join(c for c in s if c.isalnum())


def _term(raw):
    name = re.sub(r"[（(]待确认[）)]$", "", (raw or "").strip()).strip()
    if not 1 <= len(name) <= 55 or not _key(name):
        return ""
    if re.search(r"[\x00-\x1f\\/@<>]|https?:|www\.|待确认|歌枠|アーカイブ|"
                 r"\b\d{1,2}:\d{2}:\d{2}\b|\.(mp4|mkv|mov|ts|m4v|webm|flv|wav|mp3|csv)\b",
                 name, re.I):
        return ""
    return " ".join(name.split())


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


def _fetch(title):
    params = urllib.parse.urlencode(dict(term=title, country="JP", media="music",
                                         entity="song", limit=25))
    req = urllib.request.Request("https://itunes.apple.com/search?" + params,
                                 headers={"Accept": "application/json",
                                          "User-Agent": "WzdTimeline/4.0"})
    with urllib.request.build_opener(_NoRedirect()).open(req, timeout=6) as response:
        data = json.loads(response.read(800000))
    if not isinstance(data, dict) or not isinstance(data.get("results"), list):
        raise ValueError("unexpected catalogue response")
    return data["results"]


def _url(value):
    if isinstance(value, str) and re.fullmatch(
            r"https://(?:music|itunes)\.apple\.com/jp/[^\s\\]+", value):
        return value
    return ""


def _result(status, evidence, url="", matches=None):
    return {"status": status, "evidence": evidence, "url": url, "matches": matches or []}


def _compare(title, artist, releases):
    title_key, artist_key = _key(title), _key(artist or "")
    by_pair = {}
    for item in releases:
        if not isinstance(item, dict):
            continue
        name, credit = item.get("trackName"), item.get("artistName")
        if not isinstance(name, str) or not isinstance(credit, str):
            continue
        name, credit = " ".join(name.split()), " ".join(credit.split())
        if not name or not credit or max(len(name), len(credit)) > 150:
            continue
        pair = (_key(name), _key(credit))
        if not all(pair) or pair in by_pair:
            continue
        same_name, same_artist = pair[0] == title_key, pair[1] == artist_key
        similarity = SequenceMatcher(None, title_key, pair[0], autojunk=False).ratio()
        if not same_name and (len(title_key) < 4 or similarity < .78):
            continue
        by_pair[pair] = ((same_name, same_artist, similarity), [name, credit],
                         _url(item.get("trackViewUrl")))
    if not by_pair:
        return _result("无匹配", "Apple 日本区检索结果未找到相符曲目")
    ranked = sorted(by_pair.values(), key=lambda x: x[0], reverse=True)
    (same_name, same_artist, _), _, url = ranked[0]
    status = ("同名同歌手" if same_artist else "同名待核") if same_name else "近似待核"
    matches = [pair for rank, pair, _ in ranked if rank[0] == same_name][:3]
    evidence = "Apple 日本区发行署名 · " + " / ".join(
        f"{name[:45]} — {credit[:42]}" for name, credit in matches[:2])
    return _result(status, evidence, url, matches)


def verify(items, report):
    """Return evidence keyed by input id. Deduplicate only within this review."""
    grouped, results = {}, {}
    for item in items:
        term = _term(item.get("title"))
        if not term:
            results[item["id"]] = _result("未查询", "无可用曲名，未发送请求")
            continue
        key = unicodedata.normalize("NFKC", term).casefold()
        grouped.setdefault(key, []).append((term, item))
    total = min(len(grouped), 32)
    failures, next_call = 0, 0
    for i, group in enumerate(grouped.values(), 1):
        title = group[0][0]
        releases = None
        if i > total:
            status, evidence = "未查询", "本轮已达到 32 个曲名的上限"
        elif failures >= 2:
            status, evidence = "网络不可用", "检索服务暂不可用，已暂停剩余请求"
        else:
            report(f"核对 Apple 日本区曲名 {i}/{total}")
            time.sleep(max(0, next_call - time.monotonic()))
            next_call = time.monotonic() + 3.2
            try:
                releases = _fetch(title)
                failures = 0
            except Exception as exc:
                failures += 1
                status, evidence = "网络不可用", "未取得联网结果，保留本地资料"
                if isinstance(exc, urllib.error.HTTPError) and exc.code in (403, 429):
                    failures = 2
                    evidence = f"Apple 暂时限制请求（HTTP {exc.code}）"
        for term, item in group:
            results[item["id"]] = (_compare(term, item.get("artist"), releases)
                                   if releases is not None else _result(status, evidence))
    return results
