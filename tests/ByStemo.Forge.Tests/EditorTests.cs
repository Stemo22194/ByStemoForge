using System.Text;
using ByStemo.Forge.Core;

namespace ByStemo.Forge.Tests;

/// <summary>Templates made and changed inside Forge.</summary>
public sealed class EditorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("forge-test-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private TemplateEditor Base(string name = "Studio") => TemplateEditor.Create(_root, name, "", "base", "html");
    private TemplateEditor Module(string name = "Orari") => TemplateEditor.Create(_root, name, "", "modulo", "html");
    private static string Text(Composition c, string path) => Encoding.UTF8.GetString(c.Files.Single(f => f.Path.Replace('\\', '/') == path).Content);
    private static readonly Dictionary<string, string> None = new();

    [Fact]
    public void New_base_and_module_work_together_at_once()
    {
        // Names that are hard to turn into a class, a key and a title.
        var module = Module("3 \"Orari\" & <b>");
        var result = Composer.Compose(Base().Template, new[] { module.Template }, new Dictionary<string, string> { ["NOME_CLIENTE"] = "Bar Rosa", ["COLORE_PRINCIPALE"] = "#112233" });
        var page = Text(result, "index.html");
        Assert.Contains("<h2>3 &quot;Orari&quot; &amp; &lt;b&gt;</h2>", page);
        Assert.Contains("class=\"m-3-orari-b\"", page);
        Assert.Contains(".m-3-orari-b h2 {", page);
        Assert.Contains("--colore-principale: #112233;", Text(result, "assets/site.css"));
        Assert.DoesNotContain("__", page.Replace("CAMPO_3_ORARI_B_TESTO", ""));
        Assert.Empty(result.Steps);
        Assert.Empty(TemplateLibrary.Load(_root).Problems);
        Assert.Equal(1, module.Template.Version);
    }

    [Fact]
    public void Creation_refuses_a_taken_name_and_leaves_nothing_behind()
    {
        Base();
        Assert.Throws<ForgeException>(() => Base("studio!"));
        Assert.Throws<ForgeException>(() => Base("!!"));
        Assert.Throws<ForgeException>(() => TemplateEditor.Create(_root, "X", "", "base", " "));
        Assert.Single(Directory.GetDirectories(_root));
        Assert.Equal(new[] { "modello.json" }, TemplateEditor.Create(_root, "Api", "", "base", "hono").Files());
    }

    [Fact]
    public void Text_waits_until_it_is_saved_and_a_session_is_one_version()
    {
        Module();
        var editor = new TemplateEditor(Template.Load(Path.Combine(_root, "orari")));
        editor.Write("sezione.html", "<p>uno</p>");
        Assert.True(editor.IsDirty && editor.IsEdited("sezione.html"));
        Assert.DoesNotContain("uno", File.ReadAllText(Path.Combine(_root, "orari", "sezione.html")));
        Assert.Contains("uno", Text(Composer.Compose(Base().Template, new[] { editor.Template }, None, preview: true, editor.Edits), "index.html"));
        editor.Save();
        editor.Write("sezione.html", "<p>due</p>");
        editor.Save(card => card.Name = "Orari di apertura");
        Assert.False(editor.IsDirty);
        var saved = Template.Load(Path.Combine(_root, "orari"));
        Assert.Equal((2, "Orari di apertura", "<p>due</p>"), (saved.Version, saved.Name, saved.ReadSource("sezione.html").Text));
        // Going back to the saved text is not a change.
        editor.Write("sezione.html", "x");
        editor.Write("sezione.html", "<p>due</p>");
        Assert.False(editor.IsDirty);
        editor.Save();
        Assert.Equal(2, Template.Load(Path.Combine(_root, "orari")).Version);
    }

    [Fact]
    public void A_mistake_in_the_card_undoes_everything_and_keeps_the_text()
    {
        var editor = Base();
        var page = editor.Saved("file/index.html");
        var card = editor.Saved("modello.json")!;
        foreach (var bad in new[] { "{", card.Replace("\"studio\"", "\"altro\"") })
        {
            editor.Write("file/index.html", "nuovo");
            editor.Write("modello.json", bad);
            Assert.Throws<ForgeException>(() => editor.Save());
            Assert.Equal(page, File.ReadAllText(Path.Combine(_root, "studio", "file", "index.html")));
            Assert.Equal(card, File.ReadAllText(Path.Combine(_root, "studio", "modello.json")));
            Assert.Equal("nuovo", editor.Read("file/index.html"));
        }
        // With the card half written, nothing else may rewrite it.
        Assert.Throws<ForgeException>(() => editor.Change(t => t.Fields.Clear()));
        Assert.Equal(6, editor.Template.Fields.Count);
        editor.Write("modello.json", card);
        Assert.Throws<ForgeException>(() => editor.Change(t => t.Fields.Add(new() { Key = "NOME_CLIENTE" })));
        Assert.Equal(6, editor.Template.Fields.Count);
        Assert.Equal(card, File.ReadAllText(Path.Combine(_root, "studio", "modello.json")));
    }

    [Fact]
    public void Files_are_added_moved_and_removed_with_the_card()
    {
        var editor = Module();
        Assert.Equal("script.html", editor.Add("script.html", "script"));
        Assert.Equal("file/assets/a/foto.svg", editor.Add("assets\\a\\foto.svg", content: "<svg/>"u8.ToArray()));
        editor.Change(t => t.Fields.Add(new() { Key = "FOTO", Label = "Foto", Type = "immagine", Example = "assets/a/foto.svg" }));
        Assert.Equal(new[] { "sezione.html", "stile.html", "script.html", "file/assets/a/foto.svg", "modello.json" }, editor.Files());

        editor.Write("sezione.html", "in corso");
        Assert.Equal("parte.html", editor.Rename("sezione.html", "parte.html"));
        Assert.Equal("in corso", editor.Read("parte.html"));
        Assert.Equal("parte.html", editor.Template.Joints!["sezioni"]);
        editor.Rename("file/assets/a/foto.svg", "img/Foto.svg");
        editor.Rename("file/img/Foto.svg", "img/foto.svg");
        Assert.Equal("img/foto.svg", editor.Template.Fields[^1].Example);
        Assert.False(Directory.Exists(Path.Combine(_root, "orari", "file", "assets")));

        editor.Delete("file/img/foto.svg");
        editor.Delete("script.html");
        Assert.Equal("", editor.Template.Fields[^1].Example);
        Assert.Equal(new[] { "parte.html", "stile.html", "modello.json" }, editor.Files());
        Assert.Equal(1, Template.Load(Path.Combine(_root, "orari")).Version);
    }

    [Fact]
    public void A_file_that_cannot_be_removed_changes_nothing()
    {
        var editor = Module();
        Assert.Throws<IOException>(() => editor.Delete("sezione.html", path => { File.Delete(path); throw new IOException(); }));
        Assert.Contains("sezione.html", editor.Files());
        Assert.Contains("<h2>Orari</h2>", editor.Saved("sezione.html"));
    }

    [Theory]
    [InlineData("")] [InlineData("../fuori.html")] [InlineData("C:/x.html")] [InlineData("a//b")] [InlineData("a?.html")] [InlineData("nul.txt")]
    [InlineData("forge.json")] [InlineData("INDEX.html")] [InlineData("index.html/a.css")] [InlineData("a.")]
    public void Names_that_cannot_work_are_refused(string path)
    {
        var editor = Base();
        var before = editor.Files();
        Assert.Throws<ForgeException>(() => editor.Add(path));
        Assert.Throws<ForgeException>(() => editor.Rename("file/assets/site.css", path));
        Assert.Equal(before, editor.Files());
    }

    [Theory]
    [InlineData("nuovo.html", "stile")] [InlineData("a/b.html", "altro")] [InlineData("modello.json", "altro")] [InlineData("x.html", "a b")] [InlineData("sezione.html", "altro")]
    public void Parts_follow_their_own_rules(string path, string joint)
    {
        var editor = Module();
        Assert.Throws<ForgeException>(() => editor.Add(path, joint));
        Assert.Equal(3, editor.Files().Count);
    }

    [Fact]
    public void Imported_files_get_a_simple_free_name()
    {
        var editor = Base();
        var source = Path.Combine(_root, "La Mia Foto.PNG");
        File.WriteAllBytes(source, new byte[] { 1, 0, 2 });
        Assert.Equal("file/assets/la-mia-foto.png", editor.Import(source, "assets"));
        Assert.Equal("file/assets/la-mia-foto-2.png", editor.Import(source, "assets"));
        Assert.Null(editor.Read("file/assets/la-mia-foto.png"));
    }

    [Fact]
    public void Uses_count_the_text_being_written_and_the_names()
    {
        var editor = Base();
        editor.Add("__NOME_CLIENTE__.txt");
        Assert.Equal(4, editor.Uses()["NOME_CLIENTE"]);
        editor.Write("file/index.html", "__NUOVA__");
        Assert.Equal(1, editor.Uses()["NOME_CLIENTE"]);
        Assert.Equal(1, editor.Uses()["NUOVA"]);
    }
}
