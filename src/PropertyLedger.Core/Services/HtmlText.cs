using System.Net;
using System.Text.RegularExpressions;

namespace PropertyLedger.Core.Services;

/// <summary>
/// 富文本（HTML）备注的工具方法。
/// Excerpt：剥离标签取纯文本摘要，用于列表/表格中的安全展示。
/// Sanitize：入库与渲染前的白名单清洗（与 fnOS 版 1.2.5 / JS 三端 v1.6 同源修复），
/// 剥离 script / style 块、事件属性与危险协议，白名单之外的标签剥壳保留内容，防存储型 XSS。
/// </summary>
public static class HtmlText
{
    private static readonly Regex ScriptStyleRegex =
        new(@"<(script|style)\b[^>]*>.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex BlockTagRegex =
        new(@"<br\s*/?>|</(p|div|li|h[1-6]|tr)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TagRegex = new(@"<[^>]+>", RegexOptions.Compiled);

    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    /// <summary>剥离 HTML 标签与脚本样式，返回纯文本摘要（超过 max 字符截断加省略号）。</summary>
    public static string Excerpt(string? html, int max = 40)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;

        var text = ScriptStyleRegex.Replace(html, " ");
        text = BlockTagRegex.Replace(text, " ");
        text = TagRegex.Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text);
        text = WhitespaceRegex.Replace(text, " ").Trim();

        if (max > 0 && text.Length > max)
            text = text[..max] + "…";
        return text;
    }

    // ── 富文本清洗（Sanitize）──────────────────────────────────────
    // 白名单标签与 fnOS / JS 各版本一致；另含 IMG（本版编辑器支持经 /api/uploads 上传的插图）。
    private static readonly HashSet<string> AllowedTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "br", "b", "strong", "i", "em", "u", "s", "strike",
        "ol", "ul", "li", "blockquote", "h1", "h2", "h3",
        "a", "code", "pre", "span", "div", "hr", "img",
    };

    private static readonly Regex CommentRegex = new(@"<!--[\s\S]*?-->", RegexOptions.Compiled);

    private static readonly Regex ScriptBlockRegex =
        new(@"<script\b[\s\S]*?</script\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ScriptOpenRegex = new(@"<script\b[^>]*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex StyleBlockRegex =
        new(@"<style\b[\s\S]*?</style\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex StyleOpenRegex = new(@"<style\b[^>]*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // 任意标签上的事件属性（含无引号形式）
    private static readonly Regex EventAttrRegex =
        new(@"\s+on[a-z0-9_\-]+\s*=\s*(?:""[^""]*""|'[^']*'|[^\s>]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex HrefAttrRegex =
        new(@"(\s+(?:href|xlink:href)\s*=\s*)(""[^""]*""|'[^']*'|[^\s>]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SrcAttrRegex =
        new(@"(\s+src\s*=\s*)(""[^""]*""|'[^']*'|[^\s>]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DangerousHrefRegex =
        new(@"^\s*(javascript:|vbscript:|data:\s*(text|application)\s*/)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // IMG 的 src 仅允许站内上传路径或 http(s)（白名单中只有 IMG 携带 src）
    private static readonly Regex SafeImgSrcRegex =
        new(@"^\s*(/api/uploads/|https?://)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AnyTagRegex =
        new(@"</?([a-zA-Z][a-zA-Z0-9:-]*)((?:[^>""]|""[^""]*""|'[^']*')*)>", RegexOptions.Compiled);

    /// <summary>
    /// 富文本 HTML 白名单清洗：剥离注释、script / style（连内容）、事件属性与危险协议，
    /// 白名单之外的标签剥壳保留文字内容；IMG 的 src 限定 /api/uploads/ 或 http(s)。
    /// 对已清洗内容重复调用结果不变（幂等），可同时用于入库与渲染。
    /// </summary>
    public static string Sanitize(string? html)
    {
        var s = html ?? string.Empty;
        if (s.Length == 0) return string.Empty;

        // 1) 注释与 script / style 整块删除（连内容一起）
        s = CommentRegex.Replace(s, string.Empty);
        s = ScriptBlockRegex.Replace(s, string.Empty);
        s = ScriptOpenRegex.Replace(s, string.Empty);
        s = StyleBlockRegex.Replace(s, string.Empty);
        s = StyleOpenRegex.Replace(s, string.Empty);

        // 2) 任意标签上的事件属性（含无引号形式）全部移除
        s = EventAttrRegex.Replace(s, string.Empty);

        // 3) 危险协议：href / xlink:href 上的 javascript|vbscript|data:text|application，
        //    src 上的非站内上传且非 http(s) —— 整个属性移除
        s = HrefAttrRegex.Replace(s, m =>
        {
            var raw = m.Groups[2].Value.Trim().Trim('"', '\'');
            return DangerousHrefRegex.IsMatch(raw) ? string.Empty : m.Value;
        });
        s = SrcAttrRegex.Replace(s, m =>
        {
            var raw = m.Groups[2].Value.Trim().Trim('"', '\'');
            return SafeImgSrcRegex.IsMatch(raw) ? m.Value : string.Empty;
        });

        // 4) 白名单之外的标签剥壳（保留内容），迭代处理嵌套
        string prev;
        do
        {
            prev = s;
            s = AnyTagRegex.Replace(s, m => AllowedTags.Contains(m.Groups[1].Value) ? m.Value : string.Empty);
        } while (prev != s);

        return s;
    }
}
