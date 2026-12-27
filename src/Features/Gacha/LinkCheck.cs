using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace HoYoGet;

internal static class LinkCheck
{
    static readonly HttpClient Client = new(new HttpClientHandler {
        AllowAutoRedirect = false, UseCookies = false
    }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1024 * 1024 };

    internal static bool IsStarRailLog(Uri uri) =>
        uri.Host == "public-operation-hkrpg.mihoyo.com" &&
        uri.AbsolutePath == "/common/hkrpg_gacha_record/api/getGachaLog";

    internal static Uri Endpoint(string link, int game, int region)
    {
        if (!Cache.Valid(link, game, region)) throw new ArgumentException();
        string[] codes = ["hk4e", "hkrpg", "nap"];
        string[] pools = ["301", "11", "2001"];
        var source = new Uri(link);
        var host = "public-operation-" + codes[game] +
            (region == 0 ? ".mihoyo.com" : "-sg.hoyoverse.com");
        var path = game == 0 ? "/gacha_info/api/getGachaLog" : "/common/gacha_record/api/getGachaLog";
        if ((game == 0 && source.AbsolutePath == "/gacha_info/api/getBeyondGachaLog") ||
            (game == 1 && IsStarRailLog(source)))
            path = source.AbsolutePath;
        var query = HttpUtility.ParseQueryString(source.Query);
        if (string.IsNullOrEmpty(query["gacha_type"])) query["gacha_type"] = pools[game];
        if (game == 2 && query["real_gacha_type"] == null && query["gacha_type"] == "2001")
            query["real_gacha_type"] = "2";
        if (string.IsNullOrEmpty(query["lang"])) query["lang"] = "zh-cn";
        query["page"] = "1";
        query["size"] = "5";
        query["end_id"] = "0";
        return new UriBuilder("https", host) { Path = path, Query = query.ToString() }.Uri;
    }

    internal static string Inspect(string json)
    {
        const string unexpected = "响应格式异常，无法确认链接是否有效。";
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("retcode", out var code)
            || code.ValueKind != JsonValueKind.Number || !code.TryGetInt32(out int rc)) return unexpected;
        if (rc != 0) {
            var msg = root.TryGetProperty("message", out var m) ? m.ToString() : "";
            if (msg.Contains("authkey", StringComparison.OrdinalIgnoreCase) &&
                (msg.Contains("timeout", StringComparison.OrdinalIgnoreCase) ||
                 msg.Contains("invalid", StringComparison.OrdinalIgnoreCase)))
                return "链接已过期或无效，请重新打开抽卡历史后获取。";
            return $"官方接口返回错误（{rc}），未能验证链接。";
        }
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array)
            return unexpected;
        foreach (var item in list.EnumerateArray())
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var id)
                || id.ValueKind is not (JsonValueKind.Number or JsonValueKind.String)
                || string.IsNullOrWhiteSpace(id.ToString())) return unexpected;
        return list.GetArrayLength() == 0 ? "验证通过，当前卡池暂无记录。" : "验证通过，已成功读取抽卡记录。";
    }

    internal static async Task<string> Verify(string link, int game, int region, CancellationToken token)
    {
        try {
            using var response = await Client.GetAsync(Endpoint(link, game, region), token);
            if (!response.IsSuccessStatusCode) return $"官方接口响应 HTTP {(int)response.StatusCode}，未能验证链接。";
            return Inspect(await response.Content.ReadAsStringAsync(token));
        }
        catch (OperationCanceledException) { return "验证超时，请稍后重试。"; }
        catch (HttpRequestException) { return "无法连接官方接口，请检查网络后重试。"; }
        catch (JsonException) { return "官方接口未返回有效 JSON，无法验证链接。"; }
        catch (Exception) { return "无法完成验证，请重新获取链接。"; }
    }
}
