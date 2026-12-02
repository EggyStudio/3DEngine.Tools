using Xunit;

namespace Tools.Tests;

public class ReviewCheckTests
{
    [NeedsPythonFact]
    public void A_Review_Whose_Done_Lines_Name_Commits_And_Items_Once_Passes()
    {
        using var repo = new Repo();
        var first = repo.Commit("a.txt", "one");
        repo.Write(".github/REVIEW.md", Review($"1. **First.** Done at `{first}`.\n\n2. **Second.** Not done.", "A reply."));
        repo.Write("DEVLOG.md", $"## 2026-12-02\n\nDone that day\n\n- Item 1 at `{first}`. First.\n");

        var (code, printed) = Programs.Attempt("reviewcheck.py", [], repo.Path);

        Assert.True(code == 0, printed);
        Assert.DoesNotContain("FAIL", printed);
    }

    [NeedsPythonFact]
    public void A_Done_Line_Naming_No_Commit_Is_Failed()
    {
        using var repo = new Repo();
        repo.Commit("a.txt", "one");
        repo.Write(".github/REVIEW.md", Review("1. **First.** Done at `deadbee`.", "A reply."));

        var (code, printed) = Programs.Attempt("reviewcheck.py", [], repo.Path);

        Assert.Equal(1, code);
        Assert.Contains("FAIL a Done line that names no commit", printed);
        Assert.Contains("deadbee", printed);
    }

    [NeedsPythonFact]
    public void An_Item_Number_Used_Twice_And_A_Devlog_Line_The_List_Does_Not_Bear_Out_Are_Failed()
    {
        using var repo = new Repo();
        var first = repo.Commit("a.txt", "one");
        var second = repo.Commit("b.txt", "two");
        repo.Write(".github/REVIEW.md", Review($"1. **First.** Done at `{first}`.\n\n1. **Again.** Done at `{second}`.", "A reply."));
        repo.Write(".github/REVIEW-ARCHIVE.md", "# Review archive\n\n2. **Archived.** Done at `" + first + "`.\n");
        repo.Write("DEVLOG.md", $"- Item 7 at `{first}`. Lost.\n- Item 2 at `{second}`. Elsewhere.\n");

        var (code, printed) = Programs.Attempt("reviewcheck.py", [], repo.Path);

        Assert.Equal(1, code);
        Assert.Contains("FAIL an item number used twice", printed);
        Assert.Contains("FAIL a devlog line for an item the list lacks", printed);
        Assert.Contains("FAIL a devlog line whose commit its item does not name", printed);
    }

    [NeedsPythonFact]
    public void A_Reply_Staged_Is_Failed_For_Each_Commit_Since_The_Last_Reply_It_Does_Not_Name_Once()
    {
        using var repo = new Repo();
        repo.Commit("a.txt", "one");
        repo.Write(".github/REVIEW.md", Review("1. **First.** Open.", "The first reply."));
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "The review.");
        var named = repo.Commit("b.txt", "two");
        var missed = repo.Commit("c.txt", "three");
        var review = Review("1. **First.** Open.", $"The first reply.\n\nThe batch, `{named}` alone.");
        repo.Write(".github/REVIEW.md", review);
        repo.Git("add", ".github/REVIEW.md");

        var (code, printed) = Programs.Attempt("reviewcheck.py", [], repo.Path, "--staged");
        Assert.Equal(1, code);
        Assert.Contains($"FAIL a commit since the last reply that the reply does not name once: {missed}", printed);
        Assert.DoesNotContain($"once: {named}", printed);

        repo.Write(".github/REVIEW.md", Review("1. **First.** Open.", $"The first reply.\n\nThe batch, `{named}` and `{missed}`."));
        repo.Git("add", ".github/REVIEW.md");
        var (passed, said) = Programs.Attempt("reviewcheck.py", [], repo.Path, "--staged");
        Assert.True(passed == 0, said);

        repo.Write(".github/REVIEW.md", Review("1. **First.** Open.", $"The first reply.\n\n`{named}`, `{missed}` and `{missed}` again."));
        repo.Git("add", ".github/REVIEW.md");
        var (twice, told) = Programs.Attempt("reviewcheck.py", [], repo.Path, "--staged");
        Assert.Equal(1, twice);
        Assert.Contains($"once: {missed}", told);
    }

    [NeedsPythonFact]
    public void A_Staged_Review_That_Changes_No_Reply_Is_Not_Read_For_The_Commits_Since()
    {
        using var repo = new Repo();
        repo.Commit("a.txt", "one");
        repo.Write(".github/REVIEW.md", Review("1. **First.** Open.", "The first reply."));
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "The review.");
        repo.Commit("b.txt", "two");
        repo.Write(".github/REVIEW.md", Review("1. **First.** Open.\n\n2. **Second.** Open.", "The first reply."));
        repo.Git("add", ".github/REVIEW.md");

        var (code, printed) = Programs.Attempt("reviewcheck.py", [], repo.Path, "--staged");

        Assert.True(code == 0, printed);
    }

    [NeedsPythonFact]
    public void A_Committed_Reply_Is_Read_Against_The_Commits_Between_It_And_The_Reply_Before()
    {
        using var repo = new Repo();
        repo.Commit("a.txt", "one");
        repo.Write(".github/REVIEW.md", Review("1. **First.** Open.", "The first reply."));
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "The review.");
        var named = repo.Commit("b.txt", "two");
        var missed = repo.Commit("c.txt", "three");
        repo.Write(".github/REVIEW.md", Review("1. **First.** Open.", $"The first reply.\n\nThe batch, `{named}`."));
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "The reply.");
        repo.Commit("d.txt", "four");

        var (code, printed) = Programs.Attempt("reviewcheck.py", [], repo.Path);

        Assert.Equal(1, code);
        Assert.Contains($"once: {missed}", printed);
        Assert.DoesNotContain($"once: {named}", printed);
    }

    private static string Review(string items, string replies) =>
        $"# Review\n\n## Now\n\n{items}\n\n## Verdicts\n\nNone yet.\n\n## Replies\n\n{replies}\n";

    private sealed class Repo : IDisposable
    {
        public Repo() => Git("init", "-q");

        public string Path { get; } = Directory.CreateTempSubdirectory("reviewcheck-").FullName;

        public void Write(string relative, string text)
        {
            var file = System.IO.Path.Combine(Path, relative);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }

        public string Git(params string[] arguments) =>
            Programs.Run("git", Path, ["-c", "user.name=Tools", "-c", "user.email=tools@example.com", "-c", "commit.gpgsign=false", .. arguments]);

        /// <summary>A commit that writes the file given, and its seven-character hash.</summary>
        public string Commit(string file, string text)
        {
            Write(file, text);
            Git("add", file);
            Git("commit", "-q", "-m", $"Writes {file}.");
            return Git("rev-parse", "--short=7", "HEAD").Trim();
        }

        // Git writes its objects read-only, which Windows will not delete until it is cleared.
        public void Dispose()
        {
            foreach (var file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Path, true);
        }
    }
}
