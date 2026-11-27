using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Partnerly.Web.TagHelpers;

// Shared building blocks of the approved design (the prototype's st(), av(), metrics(), row(), head(), empty(), field(),
// open()). All text goes through the encoder (SetContent / attributes); only constant markup uses SetHtmlContent.

/// <summary>&lt;status-chip value="Accepted" /&gt; → &lt;span class="status"&gt;. Tone follows the prototype's st() rules.</summary>
[HtmlTargetElement("status-chip", TagStructure = TagStructure.WithoutEndTag)]
public sealed partial class StatusChipTagHelper : TagHelper
{
    public string Value { get; set; } = "";
    /// <summary>Optional override: "pending", "bad" or "" (positive).</summary>
    public string? Tone { get; set; }

    [GeneratedRegex("Pending|pending|approval|Submitted|Counteroffer|Sent|Proposed|Awaiting|Draft|Reported|Planned|requested|Requested|In review")]
    private static partial Regex PendingWords();
    [GeneratedRegex("Revoked|Declined|Suspended|Cancelled|Withdrawn|Closed|Hidden|Expired|Late|Disputed|Rejected")]
    private static partial Regex BadWords();

    public static string ToneOf(string value) => PendingWords().IsMatch(value) ? "pending" : BadWords().IsMatch(value) ? "bad" : "";

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = "span";
        output.TagMode = TagMode.StartTagAndEndTag;
        var tone = Tone ?? ToneOf(Value);
        output.Attributes.SetAttribute("class", tone.Length == 0 ? "status" : "status " + tone);
        output.Content.SetContent(Value);
    }
}

/// <summary>&lt;avatar name="Maison Bloom" /&gt; → initials tile.</summary>
[HtmlTargetElement("avatar", TagStructure = TagStructure.WithoutEndTag)]
public sealed class AvatarTagHelper : TagHelper
{
    public string Name { get; set; } = "";

    public static string Initials(string name) =>
        string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = "span";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", "avatar");
        output.Attributes.SetAttribute("aria-hidden", "true");
        output.Content.SetContent(Initials(Name));
    }
}

/// <summary>&lt;stat-tile label="" value="" note="" /&gt; → one .metric inside a .metrics row.</summary>
[HtmlTargetElement("stat-tile", TagStructure = TagStructure.WithoutEndTag)]
public sealed class StatTileTagHelper : TagHelper
{
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";
    public string? Note { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", "metric");
        var html = new TagBuilder("small");
        html.InnerHtml.Append(Label);
        output.Content.AppendHtml(html);
        var strong = new TagBuilder("strong");
        strong.InnerHtml.Append(Value);
        output.Content.AppendHtml(strong);
        var note = new TagBuilder("small");
        note.InnerHtml.Append(Note ?? "");
        output.Content.AppendHtml(note);
    }
}

/// <summary>&lt;empty-state text="No conversations." /&gt; or with child content (e.g. a call to action).</summary>
[HtmlTargetElement("empty-state")]
public sealed class EmptyStateTagHelper : TagHelper
{
    public string Text { get; set; } = "";

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var child = await output.GetChildContentAsync();
        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", "empty");
        var p = new TagBuilder("p");
        p.InnerHtml.Append(Text);
        output.Content.SetHtmlContent(p);
        if (!child.IsEmptyOrWhiteSpace) output.Content.AppendHtml(child);
    }
}

/// <summary>&lt;page-head title="Campaigns." lead="…"&gt;actions&lt;/page-head&gt; → the prototype's head().</summary>
[HtmlTargetElement("page-head")]
public sealed class PageHeadTagHelper : TagHelper
{
    public string Title { get; set; } = "";
    public string? Lead { get; set; }
    public string? Eyebrow { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var child = await output.GetChildContentAsync();
        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", "head");
        var text = new TagBuilder("div");
        if (!string.IsNullOrEmpty(Eyebrow))
        {
            var eyebrow = new TagBuilder("div");
            eyebrow.AddCssClass("eyebrow");
            eyebrow.InnerHtml.Append(Eyebrow);
            text.InnerHtml.AppendHtml(eyebrow);
        }
        var h1 = new TagBuilder("h1");
        h1.InnerHtml.Append(Title);
        text.InnerHtml.AppendHtml(h1);
        if (!string.IsNullOrEmpty(Lead))
        {
            var p = new TagBuilder("p");
            p.InnerHtml.Append(Lead);
            text.InnerHtml.AppendHtml(p);
        }
        output.Content.SetHtmlContent(text);
        if (!child.IsEmptyOrWhiteSpace)
        {
            var actions = new TagBuilder("div");
            actions.AddCssClass("row");
            actions.InnerHtml.AppendHtml(child);
            output.Content.AppendHtml(actions);
        }
    }
}

/// <summary>&lt;line-row name="" detail="" avatar="true"&gt;actions&lt;/line-row&gt; → the prototype's row().</summary>
[HtmlTargetElement("line-row")]
public sealed class LineRowTagHelper : TagHelper
{
    public string Name { get; set; } = "";
    public string? Detail { get; set; }
    public bool Avatar { get; set; } = true;
    /// <summary>Optional link for the title.</summary>
    public string? Href { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var child = await output.GetChildContentAsync();
        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", "line");
        if (Avatar)
        {
            var avatar = new TagBuilder("span");
            avatar.AddCssClass("avatar");
            avatar.Attributes["aria-hidden"] = "true";
            avatar.InnerHtml.Append(AvatarTagHelper.Initials(Name));
            output.Content.AppendHtml(avatar);
        }
        var body = new TagBuilder("div");
        body.AddCssClass("grow");
        var title = new TagBuilder(Href == null ? "b" : "a");
        if (Href != null)
        {
            title.Attributes["href"] = Href;
            title.AddCssClass("rowlink");
        }
        title.InnerHtml.Append(Name);
        body.InnerHtml.AppendHtml(title);
        if (!string.IsNullOrEmpty(Detail))
        {
            var p = new TagBuilder("p");
            p.InnerHtml.Append(Detail);
            body.InnerHtml.AppendHtml(p);
        }
        output.Content.AppendHtml(body);
        if (!child.IsEmptyOrWhiteSpace) output.Content.AppendHtml(child);
    }
}

/// <summary>&lt;kv label="Fee" value="800 TND" /&gt; → the prototype's kv() line.</summary>
[HtmlTargetElement("kv", TagStructure = TagStructure.WithoutEndTag)]
public sealed class KeyValueTagHelper : TagHelper
{
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", "line between");
        var small = new TagBuilder("small");
        small.InnerHtml.Append(Label);
        var b = new TagBuilder("b");
        b.InnerHtml.Append(Value);
        output.Content.AppendHtml(small);
        output.Content.AppendHtml(b);
    }
}

/// <summary>
/// &lt;field asp-for="Title" /&gt; → the prototype's field(): &lt;label&gt;Label&lt;input&gt;&lt;/label&gt; plus the field's
/// validation message. type="textarea" renders a textarea; extra attributes (min, step, autocomplete…) pass through.
/// </summary>
[HtmlTargetElement("field", TagStructure = TagStructure.WithoutEndTag)]
public sealed class FieldTagHelper(IHtmlGenerator generator) : TagHelper
{
    [HtmlAttributeName("asp-for")] public ModelExpression For { get; set; } = null!;
    public string? Label { get; set; }
    public string? Type { get; set; }
    public int Rows { get; set; } = 4;
    [HtmlAttributeNotBound, ViewContext] public ViewContext ViewContext { get; set; } = null!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = "label";
        output.TagMode = TagMode.StartTagAndEndTag;
        var extra = output.Attributes.ToList();
        output.Attributes.Clear();
        output.Content.Append(Label ?? For.Metadata.GetDisplayName());
        TagBuilder control;
        if (Type == "textarea")
            control = generator.GenerateTextArea(ViewContext, For.ModelExplorer, For.Name, Rows, 0, null);
        else
        {
            var type = Type ?? InferType();
            var value = type == "password" ? null : FormatValue(For.Model);
            control = generator.GenerateTextBox(ViewContext, For.ModelExplorer, For.Name, value, null, null);
            control.Attributes["type"] = type;
            if (type == "password") control.Attributes.Remove("value");
        }
        foreach (var attribute in extra) control.MergeAttribute(attribute.Name, attribute.Value?.ToString() ?? "", replaceExisting: true);
        if (For.Metadata.IsRequired && For.Metadata.ModelType != typeof(bool)) control.MergeAttribute("required", "required");
        if (For.Metadata.ValidatorMetadata.OfType<System.ComponentModel.DataAnnotations.StringLengthAttribute>().FirstOrDefault() is { } length)
            control.MergeAttribute("maxlength", length.MaximumLength.ToString(System.Globalization.CultureInfo.InvariantCulture));
        output.Content.AppendHtml(control);
        var message = generator.GenerateValidationMessage(ViewContext, For.ModelExplorer, For.Name, null, "span", new { @class = "error" });
        if (message.HasInnerHtml) output.Content.AppendHtml(message);
    }

    private string InferType()
    {
        var type = Nullable.GetUnderlyingType(For.Metadata.ModelType) ?? For.Metadata.ModelType;
        if (For.Metadata.DataTypeName == "Password") return "password";
        if (For.Metadata.DataTypeName == "EmailAddress" || For.Name.EndsWith("Email", StringComparison.Ordinal)) return "email";
        if (type == typeof(DateOnly) || For.Metadata.DataTypeName == "Date") return "date";
        if (type == typeof(decimal) || type == typeof(int)) return "number";
        return "text";
    }

    private static string? FormatValue(object? value) => value switch
    {
        null => null,
        DateOnly d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        decimal m => m == 0 ? null : m.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)
    };
}

/// <summary>
/// &lt;ui-dialog label="Counteroffer" title="Make a counteroffer" button="secondary"&gt;form&lt;/ui-dialog&gt;.
/// Without JavaScript it is a &lt;details&gt; disclosure with the form inline (a normal POST). dialogs.js turns it into a
/// modal &lt;dialog&gt; (focus trapped, Esc closes) without changing the form.
/// </summary>
[HtmlTargetElement("ui-dialog")]
public sealed class DialogTagHelper : TagHelper
{
    public string Label { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>Button style: "", "secondary", "green", "danger", "text".</summary>
    public string Button { get; set; } = "secondary";
    public bool Open { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var child = await output.GetChildContentAsync();
        output.TagName = "details";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", "ui-dialog");
        if (Open) output.Attributes.SetAttribute("open", "open");
        var summary = new TagBuilder("summary");
        summary.AddCssClass("btn");
        if (Button.Length > 0) summary.AddCssClass(Button);
        summary.InnerHtml.Append(Label);
        var body = new TagBuilder("div");
        body.AddCssClass("ui-dialog-body");
        var head = new TagBuilder("div");
        head.AddCssClass("row between");
        var h2 = new TagBuilder("h2");
        h2.InnerHtml.Append(Title);
        head.InnerHtml.AppendHtml(h2);
        body.InnerHtml.AppendHtml(head);
        body.InnerHtml.AppendHtml(child);
        output.Content.AppendHtml(summary);
        output.Content.AppendHtml(body);
    }
}
