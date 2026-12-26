using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BlueAdmin.IntegrationTests.Fakes;

/// <summary>
/// What the contract gained after 1.0 (docs/05 3.6): mailbox keys of the card (5.4), a group's mail (5.5), add-ins (5.6), calendar sharing (9.2),
/// email apps (10.5) and active users by platform (10.6). Off, the product is an older one: no such keys, reports or endpoints.
/// </summary>
public sealed partial class FakeProduct
{
    /// <summary>The product has the parts of the contract added in 2026-12 (P-MAIL-19 to 24, P-OFFICE-15 and 16).</summary>
    public bool Extended { get; set; }

    private static readonly string[] PersonKeys = ["webAccess", "showInAddressList"];
    private static readonly string[] SharedKeys = ["autoReplyEnabled", "autoReplyMessage", "saveSentAs", "saveSentOnBehalf"];
    private static readonly string[] AccessKeys = ["fullAccess", "sendAs", "sendOnBehalf"];

    /// <summary>The mailbox keys this card has beyond the first ones: a person's, or a shared mailbox's (docs/05 5.4).</summary>
    private string[] MailboxKeys(string sub) => !Extended || Key != "MAIL" ? []
        : [.. AccessKeys, .. blueId.Data.Users[sub].AccountType == "RESOURCE" ? SharedKeys : PersonKeys];

    private IEnumerable<object> MailboxFields(HttpContext ctx, string sub, Dictionary<string, JsonElement> card)
    {
        var person = blueId.Data.Users[sub].AccountType != "RESOURCE";
        foreach (var key in MailboxKeys(sub))
        {
            var (en, vi) = key switch
            {
                "fullAccess" => ("Full access", "Toàn quyền"),
                "sendAs" => ("Send as", "Gửi với tư cách"),
                "sendOnBehalf" => ("Send on behalf", "Gửi thay"),
                "webAccess" => ("BlueMail on the web", "BlueMail trên web"),
                "showInAddressList" => ("Show in the address book", "Hiện trong sổ địa chỉ"),
                "autoReplyEnabled" => ("Automatic replies", "Trả lời tự động"),
                "autoReplyMessage" => ("Reply message", "Nội dung trả lời"),
                "saveSentAs" => ("Keep a copy of mail sent as this mailbox", "Giữ bản sao thư gửi với tư cách hộp thư này"),
                _ => ("Keep a copy of mail sent on behalf", "Giữ bản sao thư gửi thay"),
            };
            var labelKey = "mail.card." + key;
            var label = L(ctx, en, vi);
            if (AccessKeys.Contains(key))
            {
                var people = card.TryGetValue(key, out var ids) ? ids.EnumerateArray().Select(i => i.GetString()!).Select(i => new { id = i, displayName = blueId.Data.Users[i].DisplayName }).ToArray() : [];
                yield return new { key, type = "users", labelKey, label, value = people, editable = true, group = "main", sensitive = person, constraints = new { maxItems = 500 } };
            }
            else if (key == "autoReplyMessage")
            {
                yield return new { key, type = "text", labelKey, label, value = card.TryGetValue(key, out var text) ? text : JsonSerializer.SerializeToElement<string?>(null), editable = true, group = "main", constraints = new { maxLength = 10_000 } };
            }
            else
            {
                yield return new { key, type = "bool", labelKey, label, value = card.TryGetValue(key, out var on) ? on : JsonSerializer.SerializeToElement(PersonKeys.Contains(key)), editable = true, required = true, group = "main" };
            }
        }
    }

    /// <summary>A person not in this organisation, or the owner of the mailbox, refuses the whole list (docs/05 5.4).</summary>
    private bool AccessAllowed(string sub, JsonElement people) =>
        people.ValueKind == JsonValueKind.Array && people.EnumerateArray().All(i => i.ValueKind == JsonValueKind.String && i.GetString() != sub
            && blueId.Data.Users.TryGetValue(i.GetString()!, out var u) && u.TenantId == blueId.Data.Users[sub].TenantId);

    private object[] ExtraSettings(HttpContext ctx) => !Extended || Key != "MAIL" ? [] :
    [
        new
        {
            key = "calendarExternalSharing", type = "enum", group = "sharing", tags = new[] { "security" }, editable = true, labelKey = "mail.center.set.calendarExternalSharing",
            label = L(ctx, "Calendar sharing outside the organization", "Chia sẻ lịch ra ngoài tổ chức"), value = Settings.TryGetValue("calendarExternalSharing", out var v) ? v : JsonSerializer.SerializeToElement("FREE_BUSY"),
            constraints = new { options = new[] { new { value = "OFF", label = L(ctx, "Off", "Tắt") }, new { value = "FREE_BUSY", label = L(ctx, "Free or busy only", "Chỉ rảnh hoặc bận") }, new { value = "FULL", label = L(ctx, "All details", "Mọi chi tiết") } } },
        },
    ];

    private object[] EmailAppsColumns(HttpContext ctx) =>
    [
        new { key = "date", type = "date", label = L(ctx, "Date", "Ngày") }, new { key = "web", type = "int", label = L(ctx, "On the web", "Trên web"), chart = true },
        new { key = "imap", type = "int", label = "IMAP", chart = true }, new { key = "smtp", type = "int", label = "SMTP", chart = true },
    ];

    private object[] PlatformColumns(HttpContext ctx) => !Extended || Key != "OFFICE" ? [] :
    [
        new { key = "activeUsersWeb", type = "int", label = L(ctx, "On the web", "Trên web"), chart = true },
        new { key = "activeUsersDesktop", type = "int", label = L(ctx, "Desktop app", "Ứng dụng máy tính"), chart = true },
    ];

    private object[] ExtraReports(HttpContext ctx) => !Extended || Key != "MAIL" ? [] :
        [new { name = "emailApps", titleKey = "mail.center.report.emailApps", title = L(ctx, "Email apps", "Ứng dụng thư"), kind = "DAILY", periods = new[] { "D7", "D30", "D90", "D180" }, columns = EmailAppsColumns(ctx) }];

    /// <summary>The latest three days are counted; before that the product did not measure yet (null, docs/05 10.2).</summary>
    private static List<Dictionary<string, object?>> Daily(DateOnly to, int days, Func<int, (string Key, object? Value)[]> cells) =>
        Enumerable.Range(0, days).Select(i =>
        {
            var row = new Dictionary<string, object?> { ["date"] = to.AddDays(-i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            foreach (var (key, value) in cells(i)) row[key] = value;
            return row;
        }).ToList();

    public sealed class FakeGroupMail
    {
        public bool AllowExternalSenders { get; set; }
        public string WhoCanPost { get; set; } = "DOMAIN";
        public List<string> Contacts { get; set; } = [];
        public List<string> Others { get; } = [];
        public int Version { get; set; } = 1;
        public string Etag => "\"g" + Version + "\"";
    }

    /// <summary>BlueID group → its mail settings (BlueMail P-MAIL-22). A group BlueMail has not heard of yet is not in it.</summary>
    public ConcurrentDictionary<string, FakeGroupMail> GroupMail { get; } = new();

    private object GroupMailDto(FakeGroup g, FakeGroupMail m) => new
    {
        id = g.Id, name = g.DisplayName, email = g.Mail, allowExternalSenders = m.AllowExternalSenders, whoCanPost = m.WhoCanPost, moderated = false,
        contacts = m.Contacts.Where(Contacts.ContainsKey).Select(i => Contacts[i]).Select(c => new { id = c.Id, displayName = c.Fields["displayName"].GetString(), email = c.Fields["email"].GetString() }).ToList(),
        otherExternalMembers = m.Others, etag = m.Etag,
    };

    public sealed class FakeAddin
    {
        public string TenantId { get; init; } = "";
        public JsonElement Manifest { get; set; }
        public string? ManifestUrl { get; set; }
        public bool Trusted { get; set; }
        public bool Enabled { get; set; } = true;
        public string Mode { get; set; } = "AVAILABLE";
        public string Scope { get; set; } = "EVERYONE";
        public List<string> Users { get; set; } = [];
        public List<string> Groups { get; set; } = [];
        public int Version { get; set; } = 1;
        public string Etag => "\"a" + Version + "\"";
        public string Id => Manifest.GetProperty("id").GetString()!;
    }

    /// <summary>Tenant/add-in id → the add-ins of BlueOffice (P-OFFICE-15).</summary>
    public ConcurrentDictionary<string, FakeAddin> Addins { get; } = new();

    /// <summary>Address → manifest BlueOffice finds there; any other address cannot be reached.</summary>
    public ConcurrentDictionary<string, string> Manifests { get; } = new();

    /// <summary>The add-in feature is off on the BlueOffice server (<c>409 addins_disabled</c>).</summary>
    public bool AddinsOff { get; set; }

    private object AddinDto(HttpContext ctx, FakeAddin a, bool saved = true)
    {
        var m = a.Manifest;
        string[] Strings(string key) => m.TryGetProperty(key, out var v) ? [.. v.EnumerateArray().Select(x => x.GetString()!)] : [];
        string? Local(string key) => m.TryGetProperty(key, out var v) ? v.GetProperty(Lang(ctx)).GetString() : null;
        return new
        {
            id = a.Id, name = Local("name"), description = Local("description"), publisher = m.GetProperty("publisher").GetString(), version = m.GetProperty("version").GetString(),
            apps = Strings("apps").Select(x => new { value = x, label = x switch { "doc" => "BlueDoc", "sheet" => "BlueSheet", _ => "BlueSlide" } }),
            permissions = Strings("permissions").Select(x => new { value = x, label = x switch { "write-document" => L(ctx, "Change the document", "Sửa tài liệu"), "selection" => L(ctx, "Read what is selected", "Đọc phần đang chọn"), _ => x } }),
            origins = Strings("allowedOrigins"), source = a.ManifestUrl is null ? "FILE" : "URL", manifestUrl = a.ManifestUrl, trusted = a.Trusted, enabled = a.Enabled,
            assignment = new
            {
                mode = a.Mode, scope = a.Scope, users = a.Users.Select(i => new { id = i, displayName = blueId.Data.Users[i].DisplayName }),
                groups = a.Groups.Select(i => new { id = i, displayName = blueId.Data.Groups[i].DisplayName }),
            },
            installs = 0, createdAt = saved ? DateTimeOffset.UtcNow : (DateTimeOffset?)null, updatedAt = saved ? DateTimeOffset.UtcNow : (DateTimeOffset?)null, etag = saved ? a.Etag : null,
        };
    }

    /// <summary>The manifest of a POST or PATCH, checked as BlueOffice does; both null when the body has none.</summary>
    private (JsonElement? Manifest, string? Url, IResult? Error) ReadManifest(JsonElement body)
    {
        JsonElement m;
        string? url = null;
        if (body.TryGetProperty("manifestUrl", out var u))
        {
            url = u.GetString()!;
            if (!Manifests.TryGetValue(url, out var text)) return (null, null, Fail(422, "manifest_unreachable", "manifestUrl"));
            m = JsonSerializer.Deserialize<JsonElement>(text);
        }
        else if (!body.TryGetProperty("manifest", out m)) return (null, null, null);
        var wrong = new[] { "id", "name", "version", "publisher", "startUrl", "allowedOrigins", "permissions", "apps" }.Where(k => !m.TryGetProperty(k, out _)).ToList();
        if (wrong.Count == 0) return (m.Clone(), url, null);
        // As BlueOffice answers: the code first, then one entry for each field.
        return (null, null, Results.Json(new { success = false, data = (object?)null, message = "manifest_invalid", errors = wrong.Select(k => new { code = "manifest_invalid", field = (string?)k }) }, statusCode: 400));
    }

    private IResult? Apply(FakeAddin a, JsonElement body)
    {
        if (body.TryGetProperty("trusted", out var t)) a.Trusted = t.GetBoolean();
        if (body.TryGetProperty("enabled", out var e)) a.Enabled = e.GetBoolean();
        if (!body.TryGetProperty("assignment", out var s)) return null;
        var users = s.GetProperty("users").EnumerateArray().Select(x => x.GetString()!).ToList();
        var groups = s.GetProperty("groups").EnumerateArray().Select(x => x.GetString()!).ToList();
        if (!users.All(i => blueId.Data.Users.TryGetValue(i, out var x) && x.TenantId == a.TenantId)) return Fail(400, "field_invalid", "assignment.users");
        if (!groups.All(i => blueId.Data.Groups.TryGetValue(i, out var x) && x.TenantId == a.TenantId)) return Fail(400, "field_invalid", "assignment.groups");
        (a.Mode, a.Scope, a.Users, a.Groups) = (s.GetProperty("mode").GetString()!, s.GetProperty("scope").GetString()!, users, groups);
        return null;
    }

    private void MapExtras(RouteGroupBuilder g)
    {
        g.MapGet("/groups/{id}", async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!Extended || Key != "MAIL") return Results.StatusCode(404);
            if (!GroupMail.TryGetValue(id, out var m) || !blueId.Data.Groups.TryGetValue(id, out var group) || group.TenantId != tid) return Fail(404, "group_not_found");
            return Ok(GroupMailDto(group, m), ctx, m.Etag);
        });

        g.MapMethods("/groups/{id}", ["PATCH"], async (HttpContext ctx, string id) =>
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return err!;
            if (!Extended || Key != "MAIL") return Results.StatusCode(404);
            if (!GroupMail.TryGetValue(id, out var m) || !blueId.Data.Groups.TryGetValue(id, out var group) || group.TenantId != tid) return Fail(404, "group_not_found");
            var ifMatch = ctx.Request.Headers.IfMatch.ToString();
            if (string.IsNullOrEmpty(ifMatch)) return Fail(412, "if_match_required");
            if (ifMatch != m.Etag) return Fail(412, "etag_mismatch");
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            foreach (var p in body.EnumerateObject())
            {
                if (p.Name is not ("allowExternalSenders" or "contacts")) return Fail(400, "field_unknown", p.Name);
                if (p.Name == "contacts" && !p.Value.EnumerateArray().All(i => Contacts.TryGetValue(i.GetString()!, out var c) && c.TenantId == tid)) return Fail(400, "field_invalid", "contacts");
            }
            if (body.TryGetProperty("allowExternalSenders", out var external)) m.AllowExternalSenders = external.GetBoolean();
            if (body.TryGetProperty("contacts", out var contacts)) m.Contacts = [.. contacts.EnumerateArray().Select(i => i.GetString()!)];
            m.Version++;
            return Ok(GroupMailDto(group, m), ctx, m.Etag);
        });

        async Task<(string? Tid, IResult? Error)> AddinCaller(HttpContext ctx)
        {
            var (caller, tid, err) = await AuthAsync(ctx);
            if (caller is null) return (null, err);
            if (!Extended || Key != "OFFICE") return (null, Results.StatusCode(404));
            return AddinsOff ? (null, Fail(409, "addins_disabled")) : (tid, null);
        }

        g.MapGet("/addins", async (HttpContext ctx) =>
        {
            var (tid, err) = await AddinCaller(ctx);
            if (tid is null) return err!;
            var search = ctx.Request.Query["search"].ToString();
            var top = int.TryParse(ctx.Request.Query["top"], out var t) ? t : 100;
            var skip = int.TryParse(ctx.Request.Query["cursor"], out var c) ? c : 0;
            var all = Addins.Values.Where(a => a.TenantId == tid && a.Manifest.GetProperty("name").GetProperty("en").GetString()!.Contains(search, StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.Id, StringComparer.Ordinal).ToList();
            return Ok(new { items = all.Skip(skip).Take(top).Select(a => AddinDto(ctx, a)), nextCursor = skip + top < all.Count ? (skip + top).ToString(CultureInfo.InvariantCulture) : null }, ctx);
        });

        g.MapGet("/addins/{id}", async (HttpContext ctx, string id) =>
        {
            var (tid, err) = await AddinCaller(ctx);
            if (tid is null) return err!;
            return Addins.TryGetValue(tid + "/" + id, out var a) ? Ok(AddinDto(ctx, a), ctx, a.Etag) : Fail(404, "addin_not_found");
        });

        g.MapPost("/addins", async (HttpContext ctx) =>
        {
            var (tid, err) = await AddinCaller(ctx);
            if (tid is null) return err!;
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var (manifest, url, bad) = ReadManifest(body);
            if (bad is not null || manifest is null) return bad ?? Fail(400, "field_required", "manifest");
            var a = new FakeAddin { TenantId = tid, Manifest = manifest.Value, ManifestUrl = url };
            if (Addins.ContainsKey(tid + "/" + a.Id)) return Fail(409, "addin_exists");
            if (Apply(a, body) is { } refused) return refused;
            if (body.TryGetProperty("dryRun", out var dry) && dry.GetBoolean()) return Ok(AddinDto(ctx, a, false), ctx);
            Addins[tid + "/" + a.Id] = a;
            return Ok(AddinDto(ctx, a), ctx, a.Etag, 201);
        });

        g.MapMethods("/addins/{id}", ["PATCH"], async (HttpContext ctx, string id) =>
        {
            var (tid, err) = await AddinCaller(ctx);
            if (tid is null) return err!;
            if (!Addins.TryGetValue(tid + "/" + id, out var a)) return Fail(404, "addin_not_found");
            var ifMatch = ctx.Request.Headers.IfMatch.ToString();
            if (string.IsNullOrEmpty(ifMatch)) return Fail(412, "if_match_required");
            if (ifMatch != a.Etag) return Fail(412, "etag_mismatch");
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var (manifest, url, bad) = ReadManifest(body);
            if (bad is not null) return bad;
            if (manifest is { } m && m.GetProperty("id").GetString() != id) return Fail(422, "addin_id_mismatch");
            if (body.TryGetProperty("dryRun", out var dry) && dry.GetBoolean()) return Ok(AddinDto(ctx, new FakeAddin { TenantId = tid, Manifest = manifest ?? a.Manifest, ManifestUrl = url }, false), ctx);
            if (Apply(a, body) is { } refused) return refused;
            if (manifest is { } next) (a.Manifest, a.ManifestUrl) = (next, url);
            a.Version++;
            return Ok(AddinDto(ctx, a), ctx, a.Etag);
        });

        g.MapDelete("/addins/{id}", async (HttpContext ctx, string id) =>
        {
            var (tid, err) = await AddinCaller(ctx);
            if (tid is null) return err!;
            return Addins.TryRemove(tid + "/" + id, out _) ? Results.NoContent() : Fail(404, "addin_not_found");
        });
    }
}
