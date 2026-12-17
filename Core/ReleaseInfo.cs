using System.Net.Http;
using System.Text.Json;

namespace Wick;

sealed record ReleaseInfo(Version Version,string Tag,bool HasZip)
{
    internal const string Project="https://github.com/m4iii/Wick";
    const string Latest="https://api.github.com/repos/m4iii/Wick/releases/latest";
    internal static readonly Version Current=new(typeof(ReleaseInfo).Assembly.GetName().Version!.ToString(3));
    internal string Notes=>$"{Project}/releases/tag/{Tag}";
    internal string Download=>HasZip?$"{Project}/releases/download/{Tag}/{FileName(Version)}":Notes;
    static string FileName(Version version)=>$"Wick-{version}-win-x64.zip";

    // Only construct links on the project host. Never launch a URL from the payload.
    internal static ReleaseInfo Parse(string json)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        string? tag=root.TryGetProperty("tag_name",out var value)?value.GetString():null;
        if(string.IsNullOrEmpty(tag) || !Version.TryParse(tag.StartsWith('v')?tag[1..]:tag,out var version) ||
           version.Build<0 || version.Revision>=0 || tag!=version.ToString() && tag!="v"+version ||
           root.TryGetProperty("draft",out var draft) && draft.GetBoolean() ||
           root.TryGetProperty("prerelease",out var pre) && pre.GetBoolean())
            throw new JsonException("Unexpected release tag");
        bool zip=root.TryGetProperty("assets",out var assets) && assets.ValueKind==JsonValueKind.Array &&
            assets.EnumerateArray().Any(a=>a.TryGetProperty("name",out var name) && name.GetString()==FileName(version));
        return new(version,tag,zip);
    }

    internal static async Task<ReleaseInfo> LatestAsync(CancellationToken token)
    {
        using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        {
            Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=2*1024*1024
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Wick-UpdateCheck");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        string json=await http.GetStringAsync(Latest,token).ConfigureAwait(false);
        return Parse(json);
    }
}
