using System.IO.Compression;
using System.Text;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.Tests;

/// <summary>What leaves Forge, and the archives of templates that come back.</summary>
public sealed class ExportTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("forge-test-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static readonly string Models = Path.Combine(Up(), "modelli");
    private static readonly TemplateLibrary Samples = TemplateLibrary.Load(Models);
    private static readonly Dictionary<string, string> Data = new() { ["NOME_CLIENTE"] = "Bar <Rosa>", ["TELEFONO"] = "02 1234567", ["EMAIL"] = "rosa@example.com", ["COLORE_PRINCIPALE"] = "#123456" };

    private static string Up()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "ByStemo.Forge.slnx"))) folder = Path.GetDirectoryName(folder)!;
        return folder;
    }

    private static Template Get(string id) => Samples.Templates.Single(t => t.Id == id);
    private static Composition Whole(params string[] modules) => Composer.Compose(Get("vetrina-locale"), modules.Select(Get).ToList(), Data);
    private static string Text(IEnumerable<OutputFile> files, string path) => Encoding.UTF8.GetString(files.Single(f => f.Path.Replace('\\', '/') == path).Content);

    private static Composition Of(params (string Path, string Text)[] files)
    {
        var composition = new Composition { Page = "index.html" };
        composition.Files.AddRange(files.Select(f => new OutputFile(f.Path, Encoding.UTF8.GetBytes(f.Text))));
        return composition;
    }

    private string Library(params string[] ids)
    {
        var root = Path.Combine(_root, "libreria-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(root);
        foreach (var id in ids)
            foreach (var file in ForgeFiles.List(Path.Combine(Models, id)))
            {
                var target = Path.Combine(root, id, file);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Path.Combine(Models, id, file), target);
            }
        return root;
    }

    [Fact]
    public void The_site_has_no_trace_of_Forge()
    {
        var files = Exporter.Site(Whole("galleria", "form-contatto"));
        Assert.DoesNotContain(files, f => f.Path is ProjectRecord.FileName or ProjectRecord.StepsName);
        Assert.All(files.Select(f => ForgeFiles.ReadText(f.Content)).OfType<TextContent>(), t => Assert.DoesNotContain("forge:", t.Text));
        Assert.Contains("class=\"galleria\"", Text(files, "index.html"));
        Assert.Contains("I moduli", Composer.WithoutJoints("<!-- I moduli -->\n  <!-- forge:sezioni -->\n"));
        Assert.Equal("a\nb // forge: nota\n", Composer.WithoutJoints("a\n  // forge:rotte\nb // forge: nota\n"));
        Assert.Equal("<p></p>", Composer.WithoutJoints("<p><!-- forge:voci --></p>"));
    }

    [Fact]
    public void An_opened_project_is_exported_as_it_is_now()
    {
        var folder = ProjectWriter.Create(Path.Combine(_root, "bar"), Get("vetrina-locale"), new[] { Get("listino") }, Data);
        var page = Path.Combine(folder, "index.html");
        File.WriteAllText(page, File.ReadAllText(page).Replace("Prima categoria", "Pizze"));
        File.WriteAllText(Path.Combine(folder, ".env"), "SEGRETO=1");
        var project = OpenedProject.Open(folder, Samples);
        var files = Exporter.Site(Composer.Compose(project.Base, new List<Template>(), project.Record.Values));
        Assert.Contains("Pizze", Text(files, "index.html"));
        Assert.DoesNotContain(files, f => f.Path is ".env" or "forge.json" or "DA-FARE.md");
    }

    [Fact]
    public void Archives_and_folders_hold_the_same_files()
    {
        var files = Exporter.Site(Whole("galleria"));
        var zip = Path.Combine(_root, "sito.zip");
        File.WriteAllText(zip, "vecchio");
        Exporter.Zip(zip, files);
        using (var archive = ZipFile.OpenRead(zip))
            Assert.Equal(files.Select(f => f.Path.Replace('\\', '/')).Order(), archive.Entries.Select(e => e.FullName).Order());
        var folder = ForgeFiles.CreateFolder(Path.Combine(_root, "sito"), files);
        Assert.Equal(files.Count, ForgeFiles.List(folder).Count);
        Assert.Throws<ForgeException>(() => ForgeFiles.CreateFolder(folder, files));
        Assert.Equal(2, Directory.GetFileSystemEntries(_root).Length);
    }

    [Fact]
    public void A_failed_archive_leaves_the_old_one()
    {
        var zip = Path.Combine(_root, "sito.zip");
        File.WriteAllText(zip, "vecchio");
        using (File.Open(zip, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<ForgeException>(() => Exporter.Zip(zip, Exporter.Site(Whole())));
        Assert.Equal("vecchio", File.ReadAllText(zip));
        Assert.Single(Directory.GetFiles(_root));
    }

    [Fact]
    public void The_single_page_needs_no_other_file()
    {
        var page = Exporter.Page(Whole("galleria", "listino", "form-contatto", "recensioni"));
        var html = Encoding.UTF8.GetString(page.Content);
        Assert.Empty(page.Left);
        Assert.DoesNotMatch("(?:src|href)=\"assets/", html);
        Assert.DoesNotContain("rel=\"stylesheet\"", html);
        Assert.Contains("#123456", html);
        Assert.Contains("src=\"data:image/svg+xml;base64,", html);
        Assert.Contains("Bar &lt;Rosa&gt;", html);
    }

    [Fact]
    public void Addresses_are_followed_wherever_they_are_written()
    {
        var page = Exporter.Page(Of(
            ("index.html", """
                <!doctype html><html><head><link rel="stylesheet" media="print" href="css/a.css?v=2"><link rel="preload" href="css/a.css"><link rel="icon" href="/img/i%20uno.png">
                <script defer src="js/app.js"></script><script src="https://example.com/x.js"></script></head>
                <body><!-- <img src="img/b.png"> --><img alt="a > b" src='img/b.png' srcset="img/b.png 1x, img/c.png 2x"><a href="index.html#qui">qui</a><a href="altra.html">altra</a><a href="#su">su</a>
                <div style="background:url(&quot;img/c.png&quot;)"></div><script>const s = '<img src="img/b.png">';</script></body></html>
                """),
            ("css\\a.css", "@import 'b.css' screen;\n/* url(no.png) */ p { background: url(../img/b.png) } q { background: url('manca.png'), url(data:x), url(#f) }"),
            ("css\\b.css", "@import url(a.css); i { src: url(\"../font/f.woff2#x\") }"),
            ("js\\app.js", "'</script>'"), ("img\\i uno.png", "1"), ("img\\b.png", "2"), ("img\\c.png", "3"), ("font\\f.woff2", "4"), ("altra.html", "5")));
        var html = Encoding.UTF8.GetString(page.Content);
        Assert.Equal(new[] { "altra.html" }, page.Left);
        Assert.Contains("<style media=\"print\">", html);
        Assert.DoesNotContain("preload", html);
        Assert.Contains("href=\"data:image/png;base64,MQ==\"", html);
        Assert.Contains("defer src=\"data:text/javascript;charset=utf-8;base64,", html);
        Assert.Contains("https://example.com/x.js", html);
        Assert.Contains("<!-- <img src=\"img/b.png\"> -->", html);
        Assert.Contains("'<img src=\"img/b.png\">'", html);
        Assert.Contains("srcset=\"data:image/png;base64,Mg== 1x, data:image/png;base64,Mw== 2x\"", html);
        Assert.Contains("href=\"#qui\"", html);
        Assert.Contains("href=\"altra.html\"", html);
        Assert.Contains("href=\"#su\"", html);
        Assert.Contains("background:url(&quot;data:image/png;base64,Mw==&quot;)", html);
        Assert.Contains("@import url(\"data:text/css;charset=utf-8;base64,", html);
        Assert.Contains("url('manca.png'), url(data:x), url(#f)", html);
        Assert.Contains("/* url(no.png) */", html);
    }

    [Fact]
    public void A_page_in_an_older_encoding_stays_readable()
    {
        var composition = Of(("index.html", ""), ("a.css", "p::before { content: '→' }"));
        composition.Files[0] = new("index.html", Encoding.Latin1.GetBytes("<html><head><meta charset=\"iso-8859-1\"><link rel=stylesheet href=a.css></head><p>perché</p></html>"));
        var bytes = Exporter.Page(composition).Content;
        Assert.True(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        Assert.Contains("→", Encoding.UTF8.GetString(bytes));
        Assert.Contains("perché", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void A_block_carries_its_code_its_files_and_the_values_of_the_base()
    {
        var files = Exporter.Block(Whole("listino", "galleria"), Get("galleria"));
        Assert.Contains("galleria__griglia", Text(files, "sezione.html"));
        Assert.DoesNotContain("__FOTO", Text(files, "sezione.html"));
        Assert.Equal(4, files.Count(f => f.Path.Contains("foto-")));
        Assert.DoesNotContain(files, f => f.Path.EndsWith("index.html") || f.Path.EndsWith("site.css"));
        Assert.Contains("--margine:", Text(files, "variabili.css"));
        var trial = Text(files, "prova.html");
        Assert.True(trial.IndexOf(".galleria {", StringComparison.Ordinal) < trial.IndexOf("</head>", StringComparison.Ordinal));
        Assert.True(trial.IndexOf("<section", StringComparison.Ordinal) < trial.IndexOf("<script", StringComparison.Ordinal));
        Assert.DoesNotContain("listino", trial);
        Assert.Contains("prima di </head>", Text(files, "LEGGIMI.txt"));
        Assert.Contains("privacy", Text(Exporter.Block(Whole("form-contatto"), Get("form-contatto")), "LEGGIMI.txt"));
    }

    [Fact]
    public void Missing_data_are_shown_with_examples_only()
    {
        var data = Exporter.WithExamples(Get("vetrina-locale").Fields, new Dictionary<string, string> { ["NOME_CLIENTE"] = "Mio", ["COLORE_PRINCIPALE"] = "sbagliato" });
        Assert.Equal("Mio", data["NOME_CLIENTE"]);
        Assert.StartsWith("#", data["COLORE_PRINCIPALE"]);
        Assert.False(data.ContainsKey("LOGO"));
    }

    [Fact]
    public void The_list_separates_what_is_done()
    {
        var steps = new[] { new ManualStep("A", "Uno"), new ManualStep("B", "Due"), new ManualStep("C", "Uno") };
        Assert.Equal("Bar: cose da fare\r\nAggiornato al 25/12/2026\r\n\r\nDa completare\r\n[ ] Uno\r\n\r\nGià fatto\r\n[x] Due\r\n",
            Exporter.Steps("Bar", steps, new HashSet<string> { "Due" }, new(2026, 12, 25)));
        Assert.Contains("niente", Exporter.Steps("Bar", Array.Empty<ManualStep>(), new HashSet<string>(), new(2026, 12, 25)));
    }

    // ---- Archives of templates

    [Fact]
    public void Templates_travel_to_another_library()
    {
        var zip = Path.Combine(_root, "modelli.zip");
        TemplateArchive.Export(zip, Samples.Templates);
        var root = Library("listino");
        using (var archive = TemplateArchive.Open(zip, root))
        {
            Assert.Empty(archive.Problems);
            Assert.Equal(Samples.Templates.Count, archive.Templates.Count);
            Assert.Equal(Arrival.Same, archive.Templates.Single(t => t.Template.Id == "listino").Arrival);
            foreach (var one in archive.Templates.Where(t => t.Arrival == Arrival.New)) archive.Add(one);
        }
        var now = TemplateLibrary.Load(root);
        Assert.Equal(Samples.Templates.Select(t => t.Fingerprint()).Order(), now.Templates.Select(t => t.Fingerprint()).Order());
        Assert.Equal(Samples.Templates.Count, Directory.GetDirectories(root).Length);
    }

    [Fact]
    public void A_different_template_is_replaced_or_kept_beside()
    {
        var zip = Path.Combine(_root, "modelli.zip");
        TemplateArchive.Export(zip, new[] { Get("listino") });
        var root = Library("listino");
        Template.Load(Path.Combine(root, "listino")).WriteSource("sezione.html", "<p>mio</p>");
        using (var archive = TemplateArchive.Open(zip, root))
        {
            Assert.Equal(Arrival.Different, archive.Templates.Single().Arrival);
            Assert.Equal("listino-2", archive.Add(archive.Templates.Single()));
        }
        Assert.Equal("Listino 2", TemplateLibrary.Load(root).Templates.Single(t => t.Id == "listino-2").Name);
        Assert.Equal("<p>mio</p>", File.ReadAllText(Path.Combine(root, "listino", "sezione.html")));

        string? thrown = null;
        using (var archive = TemplateArchive.Open(zip, root))
            archive.Replace(archive.Templates.Single(), old => { thrown = File.ReadAllText(Path.Combine(old, "sezione.html")); Directory.Delete(old, true); });
        Assert.Equal("<p>mio</p>", thrown);
        Assert.Equal(Get("listino").Fingerprint(), Template.Load(Path.Combine(root, "listino")).Fingerprint());
        Assert.Equal(2, Directory.GetDirectories(root).Length);
    }

    [Fact]
    public void An_old_template_that_cannot_be_thrown_away_is_not_lost()
    {
        var zip = Path.Combine(_root, "modelli.zip");
        TemplateArchive.Export(zip, new[] { Get("listino") });
        var root = Library("listino");
        Template.Load(Path.Combine(root, "listino")).WriteSource("sezione.html", "<p>mio</p>");
        using (var archive = TemplateArchive.Open(zip, root))
            Assert.Throws<ForgeException>(() => archive.Replace(archive.Templates.Single(), _ => throw new IOException("cestino")));
        Assert.Contains(Directory.GetFiles(root, "sezione.html", SearchOption.AllDirectories), f => File.ReadAllText(f) == "<p>mio</p>");
    }

    [Theory]
    [InlineData("../fuori/modello.json")]
    [InlineData("a/file:nascosto")]
    [InlineData("C:/fuori.txt")]
    public void An_archive_cannot_write_outside_the_library(string name)
    {
        var zip = Path.Combine(_root, "strano.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create)) archive.CreateEntry(name).Open().Dispose();
        var root = Library();
        Assert.Throws<ForgeException>(() => TemplateArchive.Open(zip, root));
        Assert.Empty(Directory.GetFileSystemEntries(root));
        Assert.False(Directory.Exists(Path.Combine(_root, "fuori")));
    }

    [Fact]
    public void Archives_that_are_not_ours_are_explained()
    {
        var root = Library();
        var zip = Path.Combine(_root, "a.zip");
        File.WriteAllText(zip, "non sono uno zip");
        Assert.Contains("ZIP", Assert.Throws<ForgeException>(() => TemplateArchive.Open(zip, root)).Message);
        File.Delete(zip);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create)) archive.CreateEntry("nota.txt").Open().Dispose();
        Assert.Contains("non contiene modelli", Assert.Throws<ForgeException>(() => TemplateArchive.Open(zip, root)).Message);
        File.Delete(zip);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("raccolta/rotto/modello.json").Open())) writer.Write("{ rotto");
        using var broken = TemplateArchive.Open(zip, root);
        Assert.StartsWith("rotto: ", Assert.Single(broken.Problems));
    }
}
