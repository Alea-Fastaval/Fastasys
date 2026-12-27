using Fastasys.ApiService.Modules.Signup.Forms;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

/// <summary>
/// A page of the signup form (the previous system: include/signup/pages/&lt;Key&gt;.json): its slug, title, order, sections, items,
/// options and display rules, kept as one JSON document in the previous system's shape (agreed 2026-12-05). The editor and the
/// signup read it through SignupFormDefinitions; SignupFormRules checks every change.
/// </summary>
[Table("signup_form_pages")]
public class SignupFormPage
{
    public const int MaxKeyLength = 32;

    // The previous system: the file name, e.g. "practical"
    [Key]
    [MaxLength(MaxKeyLength)]
    public string Key { get; set; } = string.Empty;

    // "json", not "jsonb": jsonb reorders object keys, and the order of keys is part of the content (the previous system shows the
    // keys in file order)
    [Column(TypeName = "json")]
    public string Definition { get; set; } = "{}";

    // Raised by every change; a change made from an older revision is refused, so two editors can't overwrite each
    // other's changes
    [ConcurrencyCheck]
    public int Revision { get; set; }
}

/// <summary>
/// A module of the signup's settings and texts (the previous system: include/signup/config/&lt;Key&gt;.json, e.g. "main" or
/// "submit"), kept as one JSON document like the file (agreed 2026-12-05). Only its values can change, not its keys.
/// </summary>
[Table("signup_config_modules")]
public class SignupConfigModule
{
    public const int MaxKeyLength = 32;

    [Key]
    [MaxLength(MaxKeyLength)]
    public string Key { get; set; } = string.Empty;

    // "json" keeps the keys in their order (see SignupFormPage.Definition)
    [Column(TypeName = "json")]
    public string Definition { get; set; } = "{}";

    [ConcurrencyCheck]
    public int Revision { get; set; }
}
