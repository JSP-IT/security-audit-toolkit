using System.Text.Json;
using SecurityAudit.Data;

namespace SecurityAudit.Seed;

/// <summary>The built-in categories and templates (catalogue.json). A new organisation gets its own copy and can change it freely.</summary>
public static class Catalogue
{
    private sealed record Texts(string En, string Fi)
    {
        public string In(string language) => language == "fi" ? Fi : En;
    }

    private sealed record CategoryEntry(string Key, Texts Name);
    private sealed record ControlEntry(string Code, string Category, int Weight, bool EvidenceRequired, Texts Title, Texts Guidance, List<FrameworkRef> Frameworks);
    private sealed record TemplateEntry(Texts Name, Texts Description, List<string> Controls);
    private sealed record Content(List<CategoryEntry> Categories, List<ControlEntry> Controls, List<TemplateEntry> Templates);

    private static readonly Lazy<Content> Built = new(() =>
    {
        using var stream = typeof(Catalogue).Assembly.GetManifestResourceStream("SecurityAudit.Seed.catalogue.json")!;
        return JsonSerializer.Deserialize<Content>(stream, JsonSerializerOptions.Web)!;
    });

    public static (List<Category> Categories, List<Template> Templates) For(Guid organization, string language, DateTime now)
    {
        var content = Built.Value;
        var categories = content.Categories.Select((c, i) => new Category
        {
            OrganizationId = organization,
            Key = c.Key,
            Name = c.Name.In(language),
            SortOrder = i,
        }).ToList();
        var templates = content.Templates.Select(t => new Template
        {
            OrganizationId = organization,
            Name = t.Name.In(language),
            Description = t.Description.In(language),
            CreatedAt = now,
            UpdatedAt = now,
            Controls = [.. t.Controls.Select((code, i) =>
            {
                var control = content.Controls.Single(c => c.Code == code);
                return new TemplateControl
                {
                    OrganizationId = organization,
                    CategoryId = categories.Single(c => c.Key == control.Category).Id,
                    Code = control.Code,
                    Title = control.Title.In(language),
                    Guidance = control.Guidance.In(language),
                    Weight = control.Weight,
                    EvidenceRequired = control.EvidenceRequired,
                    SortOrder = i,
                    Frameworks = [.. control.Frameworks.Select(f => new FrameworkRef { Framework = f.Framework, Reference = f.Reference })],
                };
            })],
        }).ToList();
        return (categories, templates);
    }
}
