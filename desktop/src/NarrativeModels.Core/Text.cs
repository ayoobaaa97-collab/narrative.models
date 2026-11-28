using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NarrativeModels.Core;

/// <summary>
/// Text normalisation and multilingual alias expansion. Mirrors the deployed app.js
/// functions norm(), indexedText() and words() so search behaves like the website.
/// </summary>
public static partial class Text
{
    static readonly string[][] AliasGroupsRaw =
    [
        ["sofa","sofas","couch","диван","диваны","كنب","صوفا"],
        ["chair","chairs","armchair","кресло","кресла","стул","стулья","كرسي","كراسي"],
        ["table","tables","desk","стол","столы","طاولة","طاولات"],
        ["bed","beds","кровать","кровати","سرير","اسرة"],
        ["light","lighting","lamp","lamps","pendant","chandelier","светильник","люстра","освещение","اضاءة","مصباح"],
        ["wood","timber","oak","walnut","деревянный","خشب"],
        ["stone","marble","travertine","камень","мрамор","رخام","حجر"],
        ["fabric","boucle","textile","ткань","букле","قماش"],
        ["plant","plants","tree","trees","растение","растения","نبات","نباتات"],
        ["bedroom","спальня","غرفة نوم"],
        ["bathroom","ванная","حمام"],
        ["living room","гостиная","صالة","غرفة معيشة"],
        ["dining","столовая","غرفة طعام"],
        ["kitchen","кухня","مطبخ"],
        ["scene","full scene","сцена","интерьер","مشهد"],
        ["texture","текстура","خامة"],
        ["material","материал","مادة"],
        ["mirror","зеркало","مرآة"],
        ["rug","carpet","ковер","سجاد"],
    ];

    public static readonly IReadOnlyList<string[]> Aliases = AliasGroupsRaw.Select(g => g.Select(Norm).ToArray()).ToArray();

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    /// <summary>NFKD, strip Latin combining marks and Arabic harakat, lower-case, collapse whitespace.</summary>
    public static string Norm(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var d = value.Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (c >= '̀' && c <= 'ͯ') continue;
            if (c >= 'ً' && c <= 'ٟ') continue;
            sb.Append(c == '_' || c == 'ـ' ? ' ' : c);
        }
        return Spaces().Replace(sb.ToString().ToLower(CultureInfo.InvariantCulture), " ").Trim();
    }

    public static string IndexedText(string value)
    {
        var s = Norm(value);
        var extra = Aliases.Where(g => g.Any(a => s.Contains(a, StringComparison.Ordinal))).Select(g => g[0]);
        return s + " " + string.Join(' ', extra);
    }

    public static string[] Words(string? value)
    {
        var q = Norm(value);
        foreach (var group in Aliases)
            foreach (var alias in group.OrderByDescending(a => a.Length))
                if (alias != group[0]) q = q.Replace(alias, group[0], StringComparison.Ordinal);
        return q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>HTTPS URL without credentials, as app.js url().</summary>
    public static string SafeUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        if (!Uri.TryCreate(value, UriKind.Absolute, out var u)) return "";
        if (u.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(u.UserInfo)) return "";
        return u.AbsoluteUri;
    }

    [GeneratedRegex(@"^https://i7amood1997-arch\.github\.io/Telegram-library/thumbs/[a-z0-9_-]+\.webp$", RegexOptions.IgnoreCase)] private static partial Regex RemoteThumb();
    [GeneratedRegex(@"^images/[a-z0-9_./-]+\.(webp|jpe?g|png|avif)$", RegexOptions.IgnoreCase)] private static partial Regex LocalImage();

    /// <summary>Accepted preview reference, as app.js image(): shared-library thumbnail or a site-relative images/ path.</summary>
    public static string SafeImage(string? value)
    {
        var v = value ?? "";
        if (RemoteThumb().IsMatch(v)) return v;
        if (LocalImage().IsMatch(v) && !v.Contains("..")) return v;
        return "";
    }

    /// <summary>Prefix FTS5 expression for the normalised words; empty when there is nothing to match.</summary>
    public static string FtsQuery(string? query)
    {
        var parts = Words(query).Select(w => "\"" + w.Replace("\"", "\"\"") + "\"*");
        return string.Join(" AND ", parts);
    }
}
