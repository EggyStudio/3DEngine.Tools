using Xunit;

namespace Tools.Tests;

public class PictureTests
{
    private const string Day = "--date=2026-12-02";

    [NeedsPythonFact]
    public void A_Dumped_Picture_Is_Kept_As_Captured_Named_By_Time_Item_And_Word_With_Its_Line()
    {
        using var repo = new Repo();
        var shot = repo.Image("shot.png", "white", 300);

        var (code, printed) = Programs.Attempt("picture.py", [], "dump", repo.Path, shot, "stamps", "--item=3", "--time=09-41", Day, "--caption=The stamps at noon.");
        var (bare, said) = Programs.Attempt("picture.py", [], "dump", repo.Path, shot, "room", "--time=09-45", Day, "--caption=The room.");

        Assert.True(code == 0, printed);
        Assert.True(bare == 0, said);
        Assert.Equal(File.ReadAllBytes(shot), File.ReadAllBytes(repo.File(".github/dump/2026-12-02/09-41-item-3-stamps.png")));
        Assert.True(File.Exists(repo.File(".github/dump/2026-12-02/09-45-room.png")));
        Assert.Equal("09-41-item-3-stamps.png | The stamps at noon.\n09-45-room.png | The room.\n", repo.Read(".github/dump/2026-12-02/captions.md"));
        Assert.Contains(".github/dump/2026-12-02/09-41-item-3-stamps.png", printed);
    }

    [NeedsPythonFact]
    public void A_Dump_Is_Refused_Where_The_Folder_Is_Not_Ignored_The_Line_Is_Not_A_Sentence_Or_The_Name_Is_Taken()
    {
        using var open = new Repo(ignored: false);
        var shot = open.Image("shot.png", "white", 300);
        var (unignored, said) = Programs.Attempt("picture.py", [], "dump", open.Path, shot, "room", "--time=09-45", Day, "--caption=The room.");
        Assert.Equal(2, unignored);
        Assert.Contains("is not ignored by git", said);
        Assert.False(Directory.Exists(open.File(".github/dump")));

        using var repo = new Repo();
        shot = repo.Image("shot.png", "white", 300);
        var (open2, said2) = Programs.Attempt("picture.py", [], "dump", repo.Path, shot, "room", "--time=09-45", Day, "--caption=The room");
        Assert.Equal(2, open2);
        Assert.Contains("one sentence ending in a full stop", said2);

        Assert.Equal(0, Programs.Attempt("picture.py", [], "dump", repo.Path, shot, "room", "--time=09-45", Day, "--caption=The room.").Code);
        var (twice, said3) = Programs.Attempt("picture.py", [], "dump", repo.Path, shot, "room", "--time=09-45", Day, "--caption=Again.");
        Assert.Equal(2, twice);
        Assert.Contains("already holds", said3);
        Assert.Equal("09-45-room.png | The room.\n", repo.Read(".github/dump/2026-12-02/captions.md"));
    }

    [NeedsPythonFact]
    public void A_Promoted_Picture_Becomes_A_Dated_WebP_Under_The_Readings_With_The_Line_The_Dump_Gave_It()
    {
        using var repo = new Repo();
        var shot = repo.Image("shot.png", "white", 800);
        Programs.Attempt("picture.py", [], "dump", repo.Path, shot, "stamps", "--item=3", "--time=09-41", Day, "--caption=The stamps at noon.");

        var (code, printed) = Programs.Attempt("picture.py", [], "promote", repo.Path, repo.File(".github/dump/2026-12-02/09-41-item-3-stamps.png"));

        Assert.True(code == 0, printed);
        var target = ".github/assets/readings/2026-12-02-item-3-stamps.webp";
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(repo.File(target))[..4]));
        Assert.Equal("800x32", repo.Size(target));
        Assert.Equal("2026-12-02-item-3-stamps.webp | The stamps at noon.\n", repo.Read(".github/assets/readings/captions.md"));
        Assert.Contains(target, printed);

        var (again, said) = Programs.Attempt("picture.py", [], "promote", repo.Path, repo.File(".github/dump/2026-12-02/09-41-item-3-stamps.png"));
        Assert.Equal(2, again);
        Assert.Contains("already holds", said);
    }

    [NeedsPythonFact]
    public void A_Promoted_Picture_Wider_Than_The_Width_Is_Scaled_To_It_And_A_Line_Given_Replaces_The_Dump_s()
    {
        using var repo = new Repo();
        var shot = repo.Image("shot.png", "white", 2000);
        Programs.Attempt("picture.py", [], "dump", repo.Path, shot, "wide", "--time=10-00", Day, "--caption=The dump's line.");

        var (code, printed) = Programs.Attempt("picture.py", [], "promote", repo.Path, repo.File(".github/dump/2026-12-02/10-00-wide.png"), "--caption=The line given.");

        Assert.True(code == 0, printed);
        Assert.Equal("1280x13", repo.Size(".github/assets/readings/2026-12-02-wide.webp"));
        Assert.Equal("2026-12-02-wide.webp | The line given.\n", repo.Read(".github/assets/readings/captions.md"));
        Assert.Contains("scaled from 2000 to 1280 wide", printed);
    }

    [NeedsPythonFact]
    public void A_Picture_Whose_Ground_Is_Not_White_Is_Refused_And_Nothing_Is_Written()
    {
        using var repo = new Repo();
        var shot = repo.Image("shot.png", "black", 300);
        Programs.Attempt("picture.py", [], "dump", repo.Path, shot, "dark", "--time=10-00", Day, "--caption=The dark one.");

        var (code, said) = Programs.Attempt("picture.py", [], "promote", repo.Path, repo.File(".github/dump/2026-12-02/10-00-dark.png"));

        Assert.Equal(2, code);
        Assert.Contains("the ground is not white", said);
        Assert.False(Directory.Exists(repo.File(".github/assets")));
    }

    [NeedsPythonFact]
    public void A_Promotion_With_No_Line_Anywhere_Is_Refused()
    {
        using var repo = new Repo();
        repo.Write(".github/dump/2026-12-02/10-00-lone.png", "");
        File.Copy(repo.Image("shot.png", "white", 300), repo.File(".github/dump/2026-12-02/10-00-lone.png"), true);

        var (code, said) = Programs.Attempt("picture.py", [], "promote", repo.Path, repo.File(".github/dump/2026-12-02/10-00-lone.png"));

        Assert.Equal(2, code);
        Assert.Contains("gives no line", said);
    }

    private sealed class Repo : IDisposable
    {
        public Repo(bool ignored = true)
        {
            Programs.Run("git", Path, "init", "-q");
            if (ignored) Write(".gitignore", "/.github/dump/\n");
        }

        public string Path { get; } = Directory.CreateTempSubdirectory("picture-").FullName;

        public string File(string relative) => System.IO.Path.Combine(Path, relative);

        public void Write(string relative, string text)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(File(relative))!);
            System.IO.File.WriteAllText(File(relative), text);
        }

        public string Read(string relative) => System.IO.File.ReadAllText(File(relative)).ReplaceLineEndings("\n");

        /// <summary>A one-shade picture of the width given, beside the repository.</summary>
        public string Image(string name, string shade, int width)
        {
            var file = System.IO.Path.Combine(Path + "-shots", name);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            var height = width == 800 ? 32 : 20;
            Programs.Run(Programs.Python.Value!, Path, "-I", "-c", $"from PIL import Image; Image.new('RGB', ({width}, {height}), '{shade}').save(r'{file}')");
            return file;
        }

        public string Size(string relative) =>
            Programs.Run(Programs.Python.Value!, Path, "-I", "-c", $"from PIL import Image; i = Image.open(r'{File(relative)}'); print(f'{{i.size[0]}}x{{i.size[1]}}', end='')");

        // Git writes its objects read-only, which Windows will not delete until it is cleared.
        public void Dispose()
        {
            foreach (var file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories)) System.IO.File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Path, true);
            if (Directory.Exists(Path + "-shots")) Directory.Delete(Path + "-shots", true);
        }
    }
}
