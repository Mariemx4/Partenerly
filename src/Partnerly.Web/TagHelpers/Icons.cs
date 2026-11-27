using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Partnerly.Web.TagHelpers;

/// <summary>
/// The prototype's two inline SVG icon sets: ic() for the side menu (stroke 1.6, document icon by default) and rspIcon()
/// for the responsive chrome (stroke 1.7, round caps). Paths are constants; no request data reaches this markup.
/// </summary>
[HtmlTargetElement("icon", TagStructure = TagStructure.WithoutEndTag)]
public sealed class IconTagHelper : TagHelper
{
    private const string Document = "<rect x=\"5\" y=\"3\" width=\"14\" height=\"18\" rx=\"2\"/><path d=\"M8 8h8m-8 4h8m-8 4h5\"/>";

    // ic(): Overview, Team, Calendar, Messages, Finances; everything else is the document icon.
    private static readonly Dictionary<string, string> Nav = new(StringComparer.OrdinalIgnoreCase)
    {
        ["overview"] = "<rect x=\"3\" y=\"3\" width=\"7\" height=\"7\" rx=\"1\"/><rect x=\"14\" y=\"3\" width=\"7\" height=\"7\" rx=\"1\"/><rect x=\"3\" y=\"14\" width=\"7\" height=\"7\" rx=\"1\"/><rect x=\"14\" y=\"14\" width=\"7\" height=\"7\" rx=\"1\"/>",
        ["team"] = "<circle cx=\"9\" cy=\"8\" r=\"3\"/><path d=\"M2 20v-2a7 7 0 0 1 14 0v2M16 5a3 3 0 0 1 0 6m2 2a6 6 0 0 1 4 6\"/>",
        ["calendar"] = "<rect x=\"3\" y=\"5\" width=\"18\" height=\"16\" rx=\"2\"/><path d=\"M7 3v4m10-4v4M3 10h18\"/>",
        ["messages"] = "<path d=\"M21 11a8 8 0 0 1-8 8H4l2-4a8 8 0 1 1 15-4Z\"/>",
        ["finances"] = "<rect x=\"3\" y=\"5\" width=\"18\" height=\"15\" rx=\"2\"/><path d=\"M15 11h6v5h-6a2.5 2.5 0 0 1 0-5z\"/>",
    };

    // rspIcons
    private static readonly Dictionary<string, string> Responsive = new(StringComparer.OrdinalIgnoreCase)
    {
        ["menu"] = "<path d=\"M4 6h16M4 12h16M4 18h16\"/>",
        ["search"] = "<circle cx=\"11\" cy=\"11\" r=\"6\"/><path d=\"m16 16 5 5\"/>",
        ["discover"] = "<circle cx=\"11\" cy=\"11\" r=\"6\"/><path d=\"m16 16 5 5\"/>",
        ["bell"] = "<path d=\"M18 8a6 6 0 0 0-12 0c0 7-3 8-3 8h18s-3-1-3-8M10 20h4\"/>",
        ["work"] = "<rect x=\"3\" y=\"7\" width=\"18\" height=\"14\" rx=\"2\"/><path d=\"M8 7V4h8v3M3 13h18\"/>",
        ["client"] = "<rect x=\"5\" y=\"3\" width=\"14\" height=\"18\" rx=\"2\"/><path d=\"M9 7h2m2 0h2m-6 4h2m2 0h2m-6 4h2m2 0h2\"/>",
        ["close"] = "<path d=\"m6 6 12 12M18 6 6 18\"/>",
        ["shield"] = "<path d=\"m12 3 8 3v6c0 5-8 9-8 9s-8-4-8-9V6z\"/><path d=\"m8 12 3 3 5-6\"/>",
        ["campaign"] = "<path d=\"m3 10 15-6v16L3 14zM7 16l2 5h3l-2-6M21 9v6\"/>",
        ["proposal"] = "<path d=\"M6 3h8l4 4v14H6zM14 3v5h4M9 12h6m-6 4h6\"/>",
        ["flag"] = "<path d=\"M5 21V4m0 1c6-5 9 5 15 0v11c-6 5-9-5-15 0\"/>",
    };

    public string Name { get; set; } = "";
    /// <summary>"nav" (side menu, ic) or "rsp" (top bar, bottom bar, drawer controls).</summary>
    public string Set { get; set; } = "nav";

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = "svg";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("viewBox", "0 0 24 24");
        output.Attributes.SetAttribute("fill", "none");
        output.Attributes.SetAttribute("stroke", "currentColor");
        output.Attributes.SetAttribute("aria-hidden", "true");
        output.Attributes.SetAttribute("focusable", "false");
        string paths;
        if (Set == "rsp")
        {
            output.Attributes.SetAttribute("stroke-width", "1.7");
            output.Attributes.SetAttribute("stroke-linecap", "round");
            output.Attributes.SetAttribute("stroke-linejoin", "round");
            paths = Responsive.GetValueOrDefault(Name) ?? Nav.GetValueOrDefault(Name) ?? Document;
        }
        else
        {
            output.Attributes.SetAttribute("stroke-width", "1.6");
            paths = Nav.GetValueOrDefault(Name) ?? Document;
        }
        output.Content.SetHtmlContent(paths);
    }
}
