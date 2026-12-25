using System.Text;
using System.Text.Json;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.Tests;

public sealed class ForgeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("forge-test-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Repo
    {
        get
        {
            var folder = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(folder, "ByStemo.Forge.slnx"))) folder = Path.GetDirectoryName(folder)!;
            return folder;
        }
    }

    private static List<Template> Shipped()
    {
        var library = TemplateLibrary.Load(Path.Combine(Repo, "modelli"));
        Assert.Empty(library.Problems);
        return library.Templates;
    }

    private static readonly Dictionary<string, string> Data = new()
    {
        ["NOME_CLIENTE"] = "Bar \"Rosa\" & Figli's </script><b>", ["TELEFONO"] = "02 1234567", ["EMAIL"] = "rosa@example.com",
        ["INDIRIZZO"] = "Via Città 3, Milano", ["ORARI"] = "Lunedì\nMartedì", ["COLORE_PRINCIPALE"] = "#1E5A4A"
    };

    private string Folder(string name, params (string Path, string Text)[] files)
    {
        var folder = Path.Combine(_root, name);
        foreach (var (path, text) in files)
        {
            var full = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }
        return folder;
    }

    private string Card(string id, string more, string kind = "base") => $$"""{"formato":1,"id":"{{id}}","tipo":"{{kind}}","nome":"{{id}}","tecnologia":"html"{{more}}}""";
    private static string Text(Composition c, string path) => Encoding.UTF8.GetString(c.Files.Single(f => f.Path.Replace('\\', '/') == path).Content);

    // ---- Placeholders

    [Theory]
    [InlineData("a.html", "<p>__N__</p>", "<p>A &amp; &quot;B&quot;</p>")]
    [InlineData("a.html", "<p title=\"__N__\">", "<p title=\"A &amp; &quot;B&quot;\">")]
    [InlineData("a.html", "<script>x='__N__'</script>__N__", "<script>x='A & \\u0022B\\u0022'</script>A &amp; &quot;B&quot;")]
    [InlineData("a.html", "<!-- <script> -->__N__", "<!-- <script> -->A &amp; &quot;B&quot;")]
    [InlineData("a.html", "<a title='>'>__N__", "<a title='>'>A &amp; &quot;B&quot;")]
    [InlineData("a.json", "{\"n\":\"__N__\"}", "{\"n\":\"A & \\u0022B\\u0022\"}")]
    [InlineData("a.md", "__N__ __ALTRO__ __N:boh__", "A & \"B\" __ALTRO__ __N:boh__")]
    [InlineData("a.txt", "__N:slug__|__N:url__|__init__", "a-b|A%20%26%20%22B%22|__init__")]
    public void Values_are_adapted_to_their_place(string file, string text, string expected)
        => Assert.Equal(expected, Placeholders.Fill(text, file, new Dictionary<string, string> { ["N"] = "A & \"B\"" }));

    [Fact]
    public void A_value_that_looks_like_a_marker_is_not_replaced_again()
        => Assert.Equal("__B__", Placeholders.Fill("__A__", "a.txt", new Dictionary<string, string> { ["A"] = "__B__", ["B"] = "x" }));

    [Theory]
    [InlineData("+39 02 123 45 67", "+39021234567")]
    [InlineData("02 1234567", "+39021234567")]
    [InlineData("0039 02/1234567", "+39021234567")]
    [InlineData("39021234567", "+39021234567")]
    [InlineData("391 1234567", "+393911234567")]
    [InlineData("+41 91 1234567", "+41911234567")]
    public void Phones(string value, string expected) => Assert.Equal(expected, Placeholders.Tel(value));

    [Theory]
    [InlineData("Città Perché & Co.", "citta-perche-co")]
    [InlineData("  --  ", "")]
    public void Slugs(string value, string expected) => Assert.Equal(expected, Placeholders.Slug(value));

    // ---- Composition

    [Fact]
    public void Shipped_templates_compose_in_order_and_leave_no_marker()
    {
        var all = Shipped();
        var modules = new[] { "recensioni", "listino", "form-contatto", "galleria" }.Select(id => all.Single(t => t.Id == id)).ToList();
        var result = Composer.Compose(all.Single(t => t.Id == "vetrina-locale"), modules, Data);
        var page = Text(result, "index.html");
        Assert.Equal("index.html", result.Page);
        foreach (var file in result.Files) Assert.Empty(Placeholders.KeysIn(Encoding.UTF8.GetString(file.Content)));
        var order = modules.Select(m => page.IndexOf($"class=\"{m.Id}\"")).ToList();
        Assert.True(order[0] > 0 && order.SequenceEqual(order.Order()));
        Assert.True(order[3] < page.IndexOf("forge:sezioni") && page.IndexOf("forge:sezioni") < page.IndexOf("<footer"));
        Assert.Contains("href=\"tel:+39021234567\">02 1234567</a>", page);
        Assert.Contains("Lunedì<br>Martedì", page);
        Assert.DoesNotContain("<b>", page);
        // The data for search engines must stay valid JSON whatever the name contains.
        var json = page[(page.IndexOf("ld+json\">") + 9)..];
        using var ld = JsonDocument.Parse(json[..json.IndexOf("</script>")]);
        Assert.Equal(Data["NOME_CLIENTE"], ld.RootElement.GetProperty("name").GetString());
        Assert.DoesNotContain("data-forge", page);
        Assert.DoesNotContain("forge-inizio", page);
    }

    [Fact]
    public void Preview_uses_examples_and_marks_fields_and_modules()
    {
        var all = Shipped();
        var result = Composer.Compose(all.Single(t => t.Id == "vetrina-locale"), all.Where(t => t.Id == "listino").ToList(),
            new Dictionary<string, string> { ["FRASE"] = "Ciao", ["TELEFONO"] = "abc" }, preview: true);
        var page = Text(result, "index.html");
        Assert.Contains("<title>Trattoria Esempio</title>", page);
        Assert.Contains("<h1><span data-forge-campo=\"NOME_CLIENTE\" data-forge-esempio>Trattoria Esempio</span></h1>", page);
        Assert.Contains("<span data-forge-campo=\"FRASE\">Ciao</span>", page);
        Assert.Contains("+39 02 0000000", page);
        Assert.Contains("<!--forge-inizio:listino-->", page);
    }

    [Fact]
    public void Shared_fields_are_asked_once_and_required_wins()
    {
        var a = new Template { Fields = { new() { Key = "EMAIL", Label = "Email" } } };
        var b = new Template { Fields = { new() { Key = "EMAIL", Label = "Altro", Required = true } } };
        var field = Assert.Single(Composer.Fields(new[] { a, b }));
        Assert.True(field.Required && field.Label == "Email" && !a.Fields[0].Required);
    }

    [Fact]
    public void Missing_joint_becomes_a_manual_step()
    {
        var b = Template.Load(Folder("b", ("modello.json", Card("b", "")), ("file/index.html", "<p>ciao</p>")));
        var result = Composer.Compose(b, Shipped().Where(t => t.Id == "listino").ToList(), new Dictionary<string, string>());
        Assert.Equal("<p>ciao</p>", Text(result, "index.html"));
        Assert.Contains("class=\"listino\"", Text(result, "da-inserire/listino/sezione.html"));
        Assert.Equal(2, result.Steps.Count(s => s.Text.StartsWith("Inserisci a mano")));
    }

    [Theory]
    [InlineData("app.ts", "a\r\n  // forge:rotte\r\nb", "a\r\nX\r\n  // forge:rotte\r\nb")]
    [InlineData("app.py", "# forge:rotte", "X\n# forge:rotte")]
    [InlineData("app.css", "a{} /* forge:rotte */", "a{} X/* forge:rotte */")]
    [InlineData("app.jsx", "<p/>\n{/* forge:rotte */}", "<p/>\nX\n{/* forge:rotte */}")]
    public void Joints_work_in_other_languages(string file, string text, string expected)
    {
        var b = Template.Load(Folder("b", ("modello.json", Card("b", "")), ("file/" + file, text)));
        var m = Template.Load(Folder("m", ("modello.json", Card("m", ",\"innesti\":{\"rotte\":\"r.txt\"}", "modulo")), ("r.txt", "X\n")));
        Assert.Equal(expected, Text(Composer.Compose(b, new[] { m }, new Dictionary<string, string>()), file));
    }

    [Fact]
    public void Same_file_in_two_templates_is_refused()
    {
        var b = Template.Load(Folder("b", ("modello.json", Card("b", "")), ("file/a.txt", "1")));
        var m = Template.Load(Folder("m", ("modello.json", Card("m", "", "modulo")), ("file/A.txt", "2")));
        Assert.Throws<ForgeException>(() => Composer.Compose(b, new[] { m }, new Dictionary<string, string>()));
    }

    [Fact]
    public void Binary_and_old_encodings_are_preserved()
    {
        var folder = Folder("b", ("modello.json", Card("b", ",\"campi\":[{\"chiave\":\"N\",\"etichetta\":\"n\",\"tipo\":\"testo\"}]")), ("file/x", ""));
        byte[] image = { 1, 0, 255, 95, 95, 78, 95, 95 }, old = { 0xE8, (byte)'_', (byte)'_', (byte)'N', (byte)'_', (byte)'_' };
        File.WriteAllBytes(Path.Combine(folder, "file", "__N__.png"), image);
        File.WriteAllBytes(Path.Combine(folder, "file", "old.txt"), old);
        File.WriteAllBytes(Path.Combine(folder, "file", "bom.txt"), Encoding.UTF8.GetPreamble().Concat("è"u8.ToArray()).ToArray());
        var files = Composer.Compose(Template.Load(folder), Array.Empty<Template>(), new Dictionary<string, string> { ["N"] = "Caffè" }).Files.ToDictionary(f => f.Path, f => f.Content);
        Assert.Equal(image, files["caffe.png"]);
        Assert.Equal(new byte[] { 0xE8, (byte)'C', (byte)'a', (byte)'f', (byte)'f', 0xE8 }, files["old.txt"]);
        Assert.Equal(5, files["bom.txt"].Length);
    }

    // ---- Library

    [Theory]
    [InlineData("{", "riga")]
    [InlineData("{\"formato\":9,\"id\":\"a\",\"nome\":\"a\"}", "formato 9")]
    [InlineData("{\"formato\":1,\"id\":\"../a\",\"nome\":\"a\"}", "id")]
    [InlineData("{\"formato\":1,\"id\":\"a\",\"nome\":\"a\",\"innesti\":{\"stile\":\"../../x\"}}", "esce")]
    [InlineData("{\"formato\":1,\"id\":\"a\",\"nome\":\"a\",\"campi\":[{\"chiave\":\"a b\"}]}", "chiave")]
    [InlineData("{\"formato\":1,\"id\":\"a\",\"nome\":\"a\",\"campi\":[{\"chiave\":\"A\",\"tipo\":\"colore\"}]}", "colore")]
    [InlineData("{\"formato\":1,\"id\":\"a\",\"nome\":\"a\",\"campi\":null}", "\"file\"")]
    public void Broken_cards_are_explained_and_do_not_stop_the_others(string card, string reason)
    {
        Folder("bad", ("modello.json", card));
        Folder("good", ("modello.json", Card("good", "")), ("file/a", "a"));
        var library = TemplateLibrary.Load(_root);
        Assert.Equal("good", Assert.Single(library.Templates).Id);
        Assert.Contains(reason, Assert.Single(library.Problems));
    }

    // ---- Creation

    [Fact]
    public void Creates_the_project_with_its_memory_and_never_overwrites()
    {
        var all = Shipped();
        var target = Path.Combine(_root, "nuova", "bar-rosa");
        var modules = all.Where(t => t.Id is "galleria" or "form-contatto").ToList();
        var first = modules[0].Steps[0];
        Assert.Equal(target, ProjectWriter.Create(target, all.Single(t => t.IsBase), modules, Data, new HashSet<string> { first }));
        using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(target, "forge.json")));
        Assert.Equal("vetrina-locale", record.RootElement.GetProperty("base").GetProperty("id").GetString());
        Assert.Equal(Data["NOME_CLIENTE"], record.RootElement.GetProperty("valori").GetProperty("NOME_CLIENTE").GetString());
        Assert.Contains("- [x] " + first, File.ReadAllText(Path.Combine(target, "DA-FARE.md")));
        Assert.True(File.Exists(Path.Combine(target, "assets", "galleria", "foto-1.svg")));
        Assert.Single(Directory.GetFileSystemEntries(Path.GetDirectoryName(target)!));

        var before = File.ReadAllText(Path.Combine(target, "index.html"));
        Assert.Contains("contiene già", Assert.Throws<ForgeException>(() => ProjectWriter.Create(target, all.Single(t => t.IsBase), modules, Data)).Message);
        Assert.Equal(before, File.ReadAllText(Path.Combine(target, "index.html")));
        Directory.CreateDirectory(Path.Combine(_root, "vuota"));
        ProjectWriter.Create(Path.Combine(_root, "vuota"), all.Single(t => t.IsBase), modules, Data);
    }

    [Theory]
    [InlineData("relativa")]
    [InlineData("C:\\")]
    [InlineData("C:\\a\\b<c")]
    public void Bad_destinations_are_refused(string target)
        => Assert.Throws<ForgeException>(() => ProjectWriter.Create(target, Shipped().Single(t => t.IsBase), Array.Empty<Template>(), Data));

    [Fact]
    public void Missing_data_stop_the_creation()
    {
        var target = Path.Combine(_root, "x");
        Assert.Throws<ForgeException>(() => ProjectWriter.Create(target, Shipped().Single(t => t.IsBase), Array.Empty<Template>(), new Dictionary<string, string>()));
        Assert.False(Directory.Exists(target));
    }

    // ---- Editing the code

    [Fact]
    public void Edits_change_only_the_project()
    {
        var all = Shipped();
        var (b, m) = (all.Single(t => t.IsBase), all.Single(t => t.Id == "listino"));
        Assert.Equal(new[] { "stile.html", "sezione.html" }, m.SourceFiles());
        Assert.Contains("file/assets/site.css", b.SourceFiles());
        var before = m.ReadSource("sezione.html").Text;
        var edits = new SourceEdits();
        edits.Set("listino", "sezione.html", "<section class=\"listino\">Menu di __NOME_CLIENTE__</section>");
        edits.Set(b.Id, "file/assets/site.css", "/* mio */");
        var target = ProjectWriter.Create(Path.Combine(_root, "p"), b, new[] { m }, Data, edits: edits);
        Assert.Contains("Menu di Bar &quot;Rosa&quot;", File.ReadAllText(Path.Combine(target, "index.html")));
        Assert.Equal("/* mio */", File.ReadAllText(Path.Combine(target, "assets", "site.css")));
        Assert.Contains("listino/sezione.html", File.ReadAllText(Path.Combine(target, "forge.json")));
        Assert.Equal(before, m.ReadSource("sezione.html").Text);
        edits.Set("listino", "sezione.html", null);
        Assert.False(edits.ContainsKey("listino"));
        Assert.Contains("Prima categoria", Text(Composer.Compose(b, new[] { m }, Data, edits: edits), "index.html"));
    }

    [Fact]
    public void Saving_code_raises_the_version_and_refuses_broken_cards()
    {
        var folder = Folder("b", ("modello.json", Card("b", "")), ("file/a.html", "\uFEFFciao"));
        var template = Template.Load(folder);
        template.WriteSource("file/a.html", "ciao");
        Assert.Equal(1, Template.Load(folder).Version);
        template.WriteSource("file/a.html", "nuovo è");
        Assert.Equal(2, Template.Load(folder).Version);
        Assert.Equal(Encoding.UTF8.GetPreamble().Concat("nuovo è"u8.ToArray()), File.ReadAllBytes(Path.Combine(folder, "file", "a.html")));
        var card = File.ReadAllText(Path.Combine(folder, "modello.json"));
        Assert.Throws<ForgeException>(() => template.WriteSource("modello.json", "{ rotto"));
        Assert.Throws<ForgeException>(() => template.WriteSource("modello.json", card.Replace("\"b\"", "\"c\"")));
        Assert.Throws<ForgeException>(() => template.WriteSource("../fuori.txt", "x"));
        Assert.Equal(card, File.ReadAllText(Path.Combine(folder, "modello.json")));
    }

    // ---- Extraction

    private const string Page = """
        <html><head><title>Trattoria Verde — Rho</title>
        <style>:root{ --bg:#fdf3e3; --rosso:#d92b2b; --ink:#2a1a12; }</style>
        <script type="application/ld+json">{"name":"Trattoria Verde","streetAddress":"Via Roma 1"}</script></head>
        <body><h1>Trattoria Verde</h1><p>La trattoria del centro. 123 45</p>
        <a href="tel:+390212345678">Chiama 02 1234 5678</a><i>+39 02 1234 5678</i> <u>347 111 2222</u><a href="https://wa.me/390212345678">Scrivi</a><a href="mailto:ciao@verde.example">x</a>
        <a href="https://maps.example/?q=Trattoria%20Verde">Via Roma 1</a>
        <footer>Trattoria Verde</footer></body></html>
        """;

    [Fact]
    public void Extracts_a_template_that_works_for_another_client()
    {
        var source = Folder("lavoro", ("index.html", Page), (".env", "SEGRETO=1"), ("node_modules/a.js", "x"), ("chiave.pem", "x"));
        var before = File.ReadAllBytes(Path.Combine(source, "index.html"));
        var extractor = new Extractor(source);
        Assert.Equal("index.html", Assert.Single(extractor.Files).Path);
        var variables = extractor.Suggest();
        Assert.Equal(new[] { "NOME_CLIENTE", "TELEFONO", "TELEFONO_2", "EMAIL", "INDIRIZZO", "COLORE_PRINCIPALE", "COLORE_SFONDO", "COLORE_TESTO" }, variables.Select(v => v.Key));
        Assert.Equal("#d92b2b", variables[5].Value);
        Assert.Single(Extractor.Find(Page, "index.html", variables), h => h.Marker == null);

        var library = Directory.CreateDirectory(Path.Combine(_root, "libreria")).FullName;
        var template = extractor.Save(library, "Trattoria base", "", "base", "html", variables, new[] { "Sito vetrina" }, Array.Empty<string>());
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(source, "index.html")));
        Assert.DoesNotContain("Verde", File.ReadAllText(Path.Combine(template.Folder, "modello.json")));
        Assert.Throws<ForgeException>(() => extractor.Save(library, "Trattoria base", "", "base", "html", variables, Array.Empty<string>(), Array.Empty<string>()));

        var result = Composer.Compose(template, Shipped().Where(t => t.Id == "listino").ToList(), Data);
        var page = Text(result, "index.html");
        foreach (var old in new[] { "Verde", "verde.example", "1234 5678", "0212345678", "347 111", "Via Roma", "#d92b2b" }) Assert.DoesNotContain(old, page);
        Assert.Contains("https://wa.me/39021234567\"", page);
        Assert.Contains("<i>+39021234567</i>", page);
        Assert.Contains("--colore-principale:#1E5A4A", page);
        Assert.True(page.IndexOf("class=\"listino\"") is var at && at > 0 && at < page.IndexOf("<footer"));
        Assert.DoesNotContain(result.Steps, s => s.Text.StartsWith("Inserisci a mano"));
    }

    [Fact]
    public void Module_parts_become_joints()
    {
        var source = Folder("pezzo", ("sezione.html", "<section>Ciao Rosa</section>"), ("assets/a.css", "a{}"));
        var template = new Extractor(source).Save(Directory.CreateDirectory(Path.Combine(_root, "lib")).FullName, "Pezzo", "", "modulo", "html",
            new[] { new Variable { Key = "NOME_CLIENTE", Label = "Nome", Value = "Rosa" } }, Array.Empty<string>(), Array.Empty<string>());
        Assert.Equal("sezione.html", template.Joints!["sezioni"]);
        Assert.Equal("<section>Ciao __NOME_CLIENTE__</section>", File.ReadAllText(Path.Combine(template.Folder, "sezione.html")));
        Assert.True(File.Exists(Path.Combine(template.FilesPath, "assets", "a.css")));
    }

    // The studio's own sites, read only and when they are on this computer.
    [Fact]
    public void Real_sites_come_back_identical()
    {
        var sites = Path.Combine(Path.GetDirectoryName(Repo)!, "Siti Attività");
        if (!Directory.Exists(sites)) return;
        foreach (var site in Directory.GetDirectories(sites))
        {
            var extractor = new Extractor(site);
            var variables = extractor.Suggest();
            Assert.Contains(variables, v => v.Key == "NOME_CLIENTE");
            foreach (var file in extractor.Files.Where(f => f.Text != null))
            {
                var template = Extractor.Replace(file.Text!.Text, file.Path, variables);
                var back = Placeholders.Fill(template, file.Path, variables.ToDictionary(v => v.Key, v => v.Value));
                // Same client, same page: only the spelling of an escaped character or of a number may differ.
                Assert.Equal(Normal(file.Text.Text), Normal(back));
            }
        }
        static string Normal(string text) => System.Text.RegularExpressions.Regex.Replace(Placeholders.Decode(text), @"\+?\d[\d ./-]{7,}\d", m => Placeholders.Tel(m.Value)).Replace("\\u0027", "'").Replace("\\u0022", "\"").ToLowerInvariant();
    }
}
