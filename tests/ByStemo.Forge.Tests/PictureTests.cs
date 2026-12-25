using System.Text;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.Tests;

/// <summary>Logo and photos of the client.</summary>
public sealed class PictureTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("forge-test-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static readonly TemplateLibrary Library = TemplateLibrary.Load(Models());
    private static Template Get(string id) => Library.Templates.Single(t => t.Id == id);
    private static string Text(Composition c, string path) => Encoding.UTF8.GetString(c.Files.Single(f => f.Path.Replace('\\', '/') == path).Content);
    private static bool Has(Composition c, string path) => c.Files.Any(f => f.Path.Replace('\\', '/') == path);

    private static string Models()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "ByStemo.Forge.slnx"))) folder = Path.GetDirectoryName(folder)!;
        return Path.Combine(folder, "modelli");
    }

    private string Put(string path, string text)
    {
        var full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    private Dictionary<string, string> Data(params (string Key, Picture[] Pictures)[] pictures)
    {
        var data = new Dictionary<string, string> { ["NOME_CLIENTE"] = "Bar Rosa", ["TELEFONO"] = "02 1234567" };
        foreach (var (key, list) in pictures) data[key] = Picture.Write(list);
        return data;
    }

    [Fact]
    public void Chosen_images_replace_the_examples()
    {
        var data = Data(("LOGO", new[] { new Picture(Put("a/Il mio logo.PNG", "L"), "") }),
            ("FOTO", new[] { new Picture(Put("a/1.jpg", "1"), "Sala \"grande\" & bar"), new Picture(Put("a/2.svg", "2"), "") }));
        var result = Composer.Compose(Get("vetrina-locale"), new[] { Get("galleria") }, data);
        var page = Text(result, "index.html");
        Assert.Contains("<img src=\"assets/immagini/logo.png\" alt=\"\">", page);
        Assert.Contains("src=\"assets/galleria/foto-1.jpg\" alt=\"Sala &quot;grande&quot; &amp; bar\"", page);
        Assert.Contains("src=\"assets/galleria/foto-2.svg\" alt=\"\"", page);
        Assert.Equal("2", Text(result, "assets/galleria/foto-2.svg"));
        Assert.False(Has(result, "assets/galleria/foto-1.svg") || Has(result, "assets/galleria/foto-3.svg"));
        Assert.DoesNotContain("forge:ripeti", page);
        Assert.DoesNotContain("__", page.Replace("galleria__", "").Replace("testata__", "").Replace("apertura__", "").Replace("chiusura__", ""));
        Assert.Equal("Sostituisci l'immagine provvisoria: icona del sito.", Assert.Single(result.Steps, s => s.Text.Contains("provvisoria")).Text);
    }

    [Fact]
    public void Without_a_choice_the_examples_stay_and_are_listed()
    {
        foreach (var preview in new[] { false, true })
        {
            var result = Composer.Compose(Get("vetrina-locale"), new[] { Get("galleria") }, Data(), preview);
            var page = Text(result, "index.html");
            Assert.Equal(4, page.Split("loading=\"lazy\"").Length - 1);
            Assert.Contains("href=\"assets/icona.svg\"", page);
            Assert.DoesNotContain("<img src=\"\"", page);
            Assert.True(Has(result, "assets/galleria/foto-4.svg"));
            Assert.Equal(2, result.Steps.Count(s => s.Text.Contains("provvisoria")));
        }
    }

    [Fact]
    public void A_missing_image_stops_the_creation_but_not_the_preview()
    {
        var data = Data(("LOGO", new[] { new Picture(Path.Combine(_root, "no.png"), "") }));
        Assert.Contains("Logo", Assert.Throws<ForgeException>(() => Composer.Compose(Get("vetrina-locale"), Array.Empty<Template>(), data)).Message);
        Composer.Compose(Get("vetrina-locale"), Array.Empty<Template>(), data, preview: true);
    }

    [Theory]
    [InlineData("index.html", "assets/logo.png")]
    [InlineData("assets/site.css", "logo.png")]
    [InlineData("en/index.html", "../assets/logo.png")]
    [InlineData("da-inserire/m/sezione.html", "assets/logo.png")]
    public void Addresses_follow_the_file_they_are_in(string from, string expected)
        => Assert.Equal(expected, Placeholders.Link(from.Replace('/', '\\'), "assets\\logo.png"));

    [Theory]
    [InlineData("a<!-- forge:ripeti F -->[__F__]<!-- forge:fine F -->b", "a[1.png][2.png]b")]
    [InlineData("{/* forge:ripeti F */}[__F__]{/* forge:fine F */}", "[1.png][2.png]")]
    [InlineData("a\r\n  <!-- forge:ripeti F -->\r\n  <i>__F__</i>\r\n  <!-- forge:fine F -->\r\nb", "a\r\n  <i>1.png</i>\r\n  <i>2.png</i>\r\nb")]
    [InlineData("<!-- forge:ripeti F -->__F__", "<!-- forge:ripeti F -->1.png")]
    public void Blocks_repeat_once_for_each_image(string text, string expected)
    {
        var pictures = new Dictionary<string, IReadOnlyList<Picture>> { ["F"] = new Picture[] { new("1.png", ""), new("2.png", "") } };
        Assert.Equal(expected, Placeholders.Fill(Placeholders.Repeat(text, pictures), "a.html", new Dictionary<string, string>(), pictures: pictures));
        pictures["F"] = Array.Empty<Picture>();
        Assert.DoesNotContain("png", Placeholders.Fill(Placeholders.Repeat(text, pictures), "a.html", new Dictionary<string, string>(), pictures: pictures));
    }

    [Fact]
    public void The_project_remembers_places_not_paths_and_can_be_opened_again()
    {
        var data = Data(("LOGO", new[] { new Picture(Put("a/logo.png", "L"), "Il logo") }));
        var folder = ProjectWriter.Create(Path.Combine(_root, "bar"), Get("vetrina-locale"), Array.Empty<Template>(), data);
        Assert.DoesNotContain(_root.Replace("\\", "\\\\"), File.ReadAllText(Path.Combine(folder, "forge.json")));
        var module = Path.Combine(_root, "m");
        Put("m/modello.json", """{"formato":1,"id":"m","tipo":"modulo","nome":"M","tecnologia":"html","innesti":{"sezioni":"s.html"},"campi":[{"chiave":"LOGO","etichetta":"Logo","tipo":"immagine"},{"chiave":"FOTO","etichetta":"Foto","tipo":"immagini"}]}""");
        Put("m/s.html", "<b><img src=\"__LOGO__\" alt=\"__LOGO:descrizione__\"></b>");
        var project = OpenedProject.Open(folder, Library);
        Assert.Equal("[{\"file\":\"assets/immagini/logo.png\",\"descrizione\":\"Il logo\"}]", project.Record.Values["LOGO"]);
        var plan = project.Plan(new[] { Template.Load(module) }, project.Record.Values);
        Assert.Contains("<b><img src=\"assets/immagini/logo.png\" alt=\"Il logo\"></b>", Encoding.UTF8.GetString(plan.Changed.Single().Content));
        Assert.Empty(plan.Added);
        // A new choice does not cover the image already used by the page.
        var other = new Dictionary<string, string>(project.Record.Values) { ["LOGO"] = Picture.Write(new[] { new Picture(Put("a/nuovo.png", "N"), "") }) };
        project.Update(Path.Combine(_root, "copie"), new[] { Template.Load(module) }, other, new HashSet<string>());
        Assert.Equal("L", File.ReadAllText(Path.Combine(folder, "assets", "immagini", "logo.png")));
        Assert.Equal("N", File.ReadAllText(Path.Combine(folder, "assets", "immagini", "logo-2.png")));
    }

    [Fact]
    public void A_project_cannot_take_images_from_elsewhere()
    {
        var folder = ProjectWriter.Create(Path.Combine(_root, "bar"), Get("vetrina-locale"), Array.Empty<Template>(), Data());
        var file = Path.Combine(folder, "forge.json");
        var text = File.ReadAllText(file);
        foreach (var bad in new[] { "C:/segreto.png", "../segreto.png", "/segreto.png" })
        {
            File.WriteAllText(file, text.Replace("\"LOGO\": \"\"", $"\"LOGO\": \"[{{\\\"file\\\":\\\"{bad}\\\",\\\"descrizione\\\":\\\"\\\"}}]\""));
            Assert.Contains("segreto", File.ReadAllText(file));
            Assert.Equal("", OpenedProject.Open(folder, Library).Record.Values["LOGO"]);
        }
    }

    [Fact]
    public void Images_of_a_finished_work_become_fields()
    {
        Put("w/index.html", "<title>Bar Rosa</title><img src=\"./img/logo%20rosa.png\"><img src=\"/img/logo rosa.png\"><img src='img/sala.jpg'><i style=\"background:url(img/sala.jpg)\"></i><img src=\"altro/img/sala.jpg\"><!-- fine -->");
        Put("w/css/a.css", "a{background:url(\"../img/sala.jpg\")}");
        Put("w/img/logo rosa.png", "L"); Put("w/img/sala.jpg", "S"); Put("w/img/mai-usata.png", "x"); Put("w/img/sala.svg", "<svg/>");
        var extractor = new Extractor(Path.Combine(_root, "w"));
        var pictures = extractor.SuggestPictures();
        Assert.Equal(new[] { "LOGO", "SALA" }, pictures.Select(p => p.Key));
        Assert.All(pictures, p => Assert.False(p.Enabled));
        foreach (var picture in pictures) picture.Enabled = true;
        var template = extractor.Save(Directory.CreateDirectory(Path.Combine(_root, "lib")).FullName, "Bar", "", "base", "html", pictures, Array.Empty<string>(), Array.Empty<string>());
        var page = File.ReadAllText(Path.Combine(template.FilesPath, "index.html"));
        Assert.Contains("<img src=\"__LOGO__\"><img src=\"__LOGO__\"><img src='__SALA__'><i style=\"background:url(__SALA__)\"></i><img src=\"altro/img/sala.jpg\">", page);
        Assert.Contains("url(\"__SALA__\")", File.ReadAllText(Path.Combine(template.FilesPath, "css", "a.css")));
        Assert.False(File.Exists(Path.Combine(template.FilesPath, "img", "sala.jpg")));
        Assert.Equal("img/sala-2.svg", template.Fields.Single(f => f.Key == "SALA").Example);

        var result = Composer.Compose(template, Array.Empty<Template>(), Data(("SALA", new[] { new Picture(Put("a/x.webp", "W"), "") })));
        Assert.Contains("url(\"../img/sala-2.webp\")", Text(result, "css/a.css"));
        Assert.Contains("src=\"img/logo.svg\"", Text(result, "index.html"));
    }

    [Fact]
    public void A_card_with_a_missing_example_is_explained()
    {
        Put("x/modello.json", """{"formato":1,"id":"x","tipo":"base","nome":"X","tecnologia":"html","campi":[{"chiave":"A","tipo":"immagine","esempio":"no.png"}]}""");
        Put("x/file/a.html", "");
        Assert.Contains("no.png", Assert.Throws<ForgeException>(() => Template.Load(Path.Combine(_root, "x"))).Message);
    }
}
