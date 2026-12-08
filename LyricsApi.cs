using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LyricBar;

/// <summary>
/// 歌词来源优先级：本地 LRC → LRCLIB（免密钥，多语种）→ 网易云音乐。
/// 本地放一份 {艺人} - {歌名}.lrc 到 %APPDATA%\LyricBar\lyrics\ 即可优先命中。
/// </summary>
public static class LyricsApi
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36");
        c.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        return c;
    }

    private static string LyricsDir => AppPaths.LyricsDir;

    public static async Task<List<LyricLine>> FetchAsync(
        string title, string artist, TimeSpan duration, CancellationToken ct = default)
    {
        var t = Clean(title);
        var a = Clean(artist);
        if (t.Length == 0) return new List<LyricLine>();

        // 1) 本地：先按清洗后的名字找，再按播放器原始标题找（带括号后缀的歌两种都能命中）
        var local = TryLocal(t, a);
        if (local.Count == 0)
        {
            var rawTitle = title.Trim();
            var rawArtist = artist.Trim();
            if (rawTitle != t || rawArtist != a) local = TryLocal(rawTitle, rawArtist);
        }

        if (local.Count > 0) return local;

        // 2) LRCLIB（人工投稿，偶尔是繁体或改词版：先把简体那版用掉，繁体留作兜底）
        var lrclib = await LrclibAsync(t, a, duration, ct).ConfigureAwait(false);
        if (lrclib.Count > 0 && !LooksTraditional(lrclib)) return lrclib;

        // 3) 网易云
        try
        {
            var ne = await NeteaseAsync(t, a, duration, ct).ConfigureAwait(false);
            if (ne.Count > 0) return ne;
        }
        catch
        {
        }

        if (lrclib.Count > 0) return lrclib;

        return new List<LyricLine>();
    }

    // ---------- 本地 ----------

    private static List<LyricLine> TryLocal(string title, string artist)
    {
        try
        {
            foreach (var candidate in new[]
                     {
                         $"{artist} - {title}.lrc",
                         $"{title}.lrc",
                         $"{title} - {artist}.lrc",
                     })
            {
                var path = Path.Combine(LyricsDir, Safe(candidate));
                if (!File.Exists(path)) continue;
                var lines = Lrc.Parse(File.ReadAllText(path));
                if (lines.Count > 0) return lines;
            }
        }
        catch
        {
        }
        return new List<LyricLine>();
    }

    private static string Safe(string name)
    {
        foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        return name.Trim();
    }

    // ---------- LRCLIB ----------

    private static async Task<List<LyricLine>> LrclibAsync(
        string title, string artist, TimeSpan duration, CancellationToken ct)
    {
        try
        {
            var url = $"https://lrclib.net/api/get?track_name={Uri.EscapeDataString(title)}";
            if (artist.Length > 0) url += $"&artist_name={Uri.EscapeDataString(artist)}";
            if (duration.TotalSeconds > 5) url += $"&duration={(int)Math.Round(duration.TotalSeconds)}";

            using (var r = await Http.GetAsync(url, ct).ConfigureAwait(false))
            {
                if (r.IsSuccessStatusCode)
                {
                    var lines = ParseSynced(await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                    if (lines.Count > 0) return lines;
                }
            }
        }
        catch
        {
        }

        try
        {
            var q = Uri.EscapeDataString($"{title} {artist}".Trim());
            using var r = await Http.GetAsync($"https://lrclib.net/api/search?q={q}", ct).ConfigureAwait(false);
            if (!r.IsSuccessStatusCode) return new List<LyricLine>();

            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return new List<LyricLine>();

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("syncedLyrics", out var sl)) continue;
                if (sl.ValueKind != JsonValueKind.String) continue;
                var lines = Lrc.Parse(sl.GetString());
                if (lines.Count > 0) return lines;
            }
        }
        catch
        {
        }

        return new List<LyricLine>();
    }

    private static List<LyricLine> ParseSynced(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("syncedLyrics", out var sl) && sl.ValueKind == JsonValueKind.String)
                return Lrc.Parse(sl.GetString());
        }
        catch
        {
        }
        return new List<LyricLine>();
    }

    // ---------- 网易云 ----------

    private static async Task<List<LyricLine>> NeteaseAsync(
        string title, string artist, TimeSpan duration, CancellationToken ct)
    {
        var keyword = string.IsNullOrWhiteSpace(artist) ? title : $"{title} {artist}";

        var candidates = new List<(double Score, long Id)>();
        using (var search = new HttpRequestMessage(HttpMethod.Post, "https://music.163.com/api/search/get/web"))
        {
            search.Headers.TryAddWithoutValidation("Referer", "https://music.163.com/");
            search.Headers.TryAddWithoutValidation("Origin", "https://music.163.com");
            search.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["s"] = keyword,
                ["type"] = "1",
                ["limit"] = "10",
                ["offset"] = "0",
            });

            using var sr = await Http.SendAsync(search, ct).ConfigureAwait(false);
            if (!sr.IsSuccessStatusCode) return new List<LyricLine>();

            using var sd = JsonDocument.Parse(await sr.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (!sd.RootElement.TryGetProperty("result", out var res)) return new List<LyricLine>();
            if (!res.TryGetProperty("songs", out var songs) || songs.ValueKind != JsonValueKind.Array) return new List<LyricLine>();
            if (songs.GetArrayLength() == 0) return new List<LyricLine>();

            foreach (var song in songs.EnumerateArray())
            {
                if (!song.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number) continue;
                var id = idEl.GetInt64();
                if (id <= 0) continue;

                var name = song.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                var arts = "";
                if (song.TryGetProperty("artists", out var aEl) && aEl.ValueKind == JsonValueKind.Array)
                    arts = string.Join("/", aEl.EnumerateArray()
                        .Select(x => x.TryGetProperty("name", out var an) ? an.GetString() ?? "" : ""));

                // 搜索第一条经常不是我们听到的那个版本：同名的港台版（繁体词）、翻唱、伴奏都可能排前面。
                var score = 0.0;
                if (name == title) score += 100;
                else if (name.Contains(title) || title.Contains(name)) score += 55;

                if (artist.Length > 0)
                {
                    if (arts.Contains(artist)) score += 80;
                    else if (arts.Length > 0) score -= 40;
                }

                if (duration.TotalMilliseconds > 1000 &&
                    song.TryGetProperty("duration", out var dEl) && dEl.ValueKind == JsonValueKind.Number)
                {
                    var diffMs = Math.Abs(dEl.GetDouble() - duration.TotalMilliseconds);
                    score += Math.Max(0, 30 - diffMs / 1000.0 * 10);
                }

                candidates.Add((score, id));
            }
        }

        if (candidates.Count == 0) return new List<LyricLine>();

        candidates.Sort((a, b) => b.Score.CompareTo(a.Score));

        // 逐个试：优先用简体词的那一版；全都繁体时退回第一条有词的（有词总比没有强）。
        List<LyricLine>? tradFallback = null;
        foreach (var (_, id) in candidates)
        {
            var lines = await NeteaseLyricAsync(id, ct).ConfigureAwait(false);
            if (lines.Count == 0) continue;

            if (LooksTraditional(lines)) { tradFallback ??= lines; continue; }
            return lines;
        }

        return tradFallback ?? new List<LyricLine>();
    }

    private static async Task<List<LyricLine>> NeteaseLyricAsync(long songId, CancellationToken ct)
    {
        using var lyricReq = new HttpRequestMessage(HttpMethod.Get,
            $"https://music.163.com/api/song/lyric?id={songId}&lv=-1&kv=-1&tv=-1");
        lyricReq.Headers.TryAddWithoutValidation("Referer", "https://music.163.com/");

        using var lr = await Http.SendAsync(lyricReq, ct).ConfigureAwait(false);
        if (!lr.IsSuccessStatusCode) return new List<LyricLine>();

        using var ld = JsonDocument.Parse(await lr.Content.ReadAsStringAsync(ct).ConfigureAwait(false));

        string? main = null, trans = null;
        if (ld.RootElement.TryGetProperty("lrc", out var l) && l.TryGetProperty("lyric", out var lv))
            main = lv.GetString();
        if (ld.RootElement.TryGetProperty("tlyric", out var tr) && tr.TryGetProperty("lyric", out var tv))
            trans = tv.GetString();

        var lines = Lrc.Parse(main);
        if (lines.Count == 0) return lines;

        lines = FilterCredits(lines);

        var translated = Lrc.Parse(trans);
        return Lrc.MergeTranslation(lines, translated);
    }

    /// <summary>粗判是不是繁体词：命中两个高频繁体字就认定（不需要整张转换表）。</summary>
    private static bool LooksTraditional(IReadOnlyList<LyricLine> lines)
    {
        var hits = 0;
        foreach (var line in lines)
        {
            foreach (var ch in line.Text)
            {
                if (TradChars.Contains(ch) && ++hits >= 2) return true;
            }
        }

        return false;
    }

    private static readonly HashSet<char> TradChars = new(
        "這們時會說對個來後愛開關讓從覺願誰歲車門問間長陽風雲聲聽夢華裡邊過還與為無細輕雙離著麼歷經應該");

    /// <summary>「作词 : 某某」这类制作信息行，占着歌词位一直显示很吵，直接丢掉。</summary>
    private static readonly Regex CreditRe = new(
        @"^\s*(作词|作曲|词|曲|编曲|制作人?|监制|出品|发行|混音|母带|录音|配唱|和声|和音|合声|吉他|箱琴|贝斯|鼓|键盘|钢琴|弦乐|打击乐|口琴|手风琴|口风琴|合成器|笛|箫|唢呐|二胡|演唱|原唱|OP|SP|统筹|策划|宣发|文案|封面|设计|出品人)\s*[:：]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>兜底：开头几行里「短标签：短内容」形态的行也算制作信息（乐器名清单永远补不全）。</summary>
    private static readonly Regex LabelRe = new(
        @"^(?![他她我你它谁说想问看听这那就])([\u4e00-\u9fa5A-Za-z][\u4e00-\u9fa5A-Za-z0-9·]{0,5})\s*[:：]\s*\S{1,24}$",
        RegexOptions.Compiled);

    private static List<LyricLine> FilterCredits(List<LyricLine> lines)
    {
        var kept = new List<LyricLine>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var text = lines[i].Text;
            if (CreditRe.IsMatch(text)) continue;
            if (LabelRe.IsMatch(text)) continue;
            kept.Add(lines[i]);
        }

        return kept;
    }


    // ---------- 清洗 ----------

    private static readonly Regex BracketRe =
        new(@"\s*[\(\[（【].*?[\)\]）】]", RegexOptions.Compiled);

    private static readonly Regex SuffixRe =
        new(@"\s*-\s*(remaster(ed)?|live|explicit|radio edit|feat\.?.*|ft\.?.*|instrumental|acoustic).*$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static string Clean(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var r = BracketRe.Replace(s, "");
        r = SuffixRe.Replace(r, "");
        r = r.Replace("　", " ");
        return Regex.Replace(r, @"\s{2,}", " ").Trim();
    }
}
