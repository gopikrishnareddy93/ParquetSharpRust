using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestEmbeddedPackageArtifacts
{
    private static string GetRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ParquetSharpRust.sln"))
                && Directory.Exists(Path.Combine(dir.FullName, "csharp")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root from test base directory.");
    }

    [Fact]
    public void SkillMarkdownHasValidFrontmatterAndRequiredSections()
    {
        var root = GetRepositoryRoot();
        var skillPath = Path.Combine(root, "skills", "parquetsharprust", "SKILL.md");
        Assert.True(File.Exists(skillPath), $"Expected embedded skill file at '{skillPath}'.");

        var content = File.ReadAllText(skillPath).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.StartsWith("---\n", content, StringComparison.Ordinal);

        var secondDelimiter = content.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        Assert.True(secondDelimiter > 4, "SKILL.md must contain closing YAML frontmatter delimiter '---'.");

        var frontmatter = content.Substring(4, secondDelimiter - 4);
        Assert.Contains("name: parquetsharprust", frontmatter, StringComparison.Ordinal);
        Assert.Contains("description:", frontmatter, StringComparison.Ordinal);
        Assert.Contains("version:", frontmatter, StringComparison.Ordinal);

        // API Selection Decision Matrix coverage
        Assert.Contains("ParquetSharpRust.Arrow.FileWriter", content, StringComparison.Ordinal);
        Assert.Contains("ParquetSharpRust.Arrow.FileReader", content, StringComparison.Ordinal);
        Assert.Contains("LogicalColumnWriter<T>", content, StringComparison.Ordinal);
        Assert.Contains("LogicalColumnReader<T>", content, StringComparison.Ordinal);
        Assert.Contains("ColumnWriter<TValue>", content, StringComparison.Ordinal);
        Assert.Contains("ColumnReader<TValue>", content, StringComparison.Ordinal);
        Assert.Contains("ParquetSharpRust.RowOriented.ParquetFile.CreateRowWriter<T>", content, StringComparison.Ordinal);
        Assert.Contains("CreateRowReader<T>", content, StringComparison.Ordinal);

        // Closed-Loop Agent Performance Tuning Workflow coverage
        Assert.Contains("ParquetInspector.Inspect", content, StringComparison.Ordinal);
        Assert.Contains("ParquetTuningAdvisor.Analyze", content, StringComparison.Ordinal);
        Assert.Contains("ParquetTuningAdvisor.AnalyzeSample", content, StringComparison.Ordinal);
        Assert.Contains(".ApplyTo(builder)", content, StringComparison.Ordinal);
        Assert.Contains(".ToCSharpBuilderCode(", content, StringComparison.Ordinal);

        foreach (var ruleCode in new[]
        {
            ParquetTuningAdvisor.RuleUnproductiveDictionary,
            ParquetTuningAdvisor.RuleFloatingPointEncoding,
            ParquetTuningAdvisor.RuleMonotonicOrTemporalDeltaEncoding,
            ParquetTuningAdvisor.RuleDecimalStorageWidth,
            ParquetTuningAdvisor.RuleRowGroupSizing,
            ParquetTuningAdvisor.RulePointLookupIndexAndBloomFilter,
            ParquetTuningAdvisor.RuleCodecSelection
        })
        {
            Assert.Contains(ruleCode, content, StringComparison.Ordinal);
        }

        // Live telemetry coverage
        Assert.Contains("InProgressRows", content, StringComparison.Ordinal);
        Assert.Contains("EstimatedInProgressBytes", content, StringComparison.Ordinal);
        Assert.Contains("EstimatedMemoryBytes", content, StringComparison.Ordinal);
        Assert.Contains("GetMetricsSnapshot()", content, StringComparison.Ordinal);
        Assert.Contains("Meter(\"ParquetSharpRust\")", content, StringComparison.Ordinal);

        // Critical Correctness & Lifecycle Rules coverage
        Assert.Contains("Close()", content, StringComparison.Ordinal);
        Assert.Contains("ParquetDataPageVersion.V2", content, StringComparison.Ordinal);
        Assert.Contains("NotSupportedException", content, StringComparison.Ordinal);
        Assert.Contains("NotImplementedException", content, StringComparison.Ordinal);
    }

    [Fact]
    public void LlmsTxtIndexesAllPublicNamespacesCoreTypesAndValidDocumentationLinks()
    {
        var root = GetRepositoryRoot();
        var llmsPath = Path.Combine(root, "llms.txt");
        Assert.True(File.Exists(llmsPath), $"Expected llms.txt at '{llmsPath}'.");

        var content = File.ReadAllText(llmsPath);

        foreach (var ns in new[]
        {
            "ParquetSharpRust",
            "ParquetSharpRust.Arrow",
            "ParquetSharpRust.RowOriented",
            "ParquetSharpRust.Schema",
            "ParquetSharpRust.Encryption",
            "ParquetSharpRust.IO"
        })
        {
            Assert.Contains(ns, content, StringComparison.Ordinal);
        }

        foreach (var coreType in new[]
        {
            "ParquetFileReader",
            "ParquetFileWriter",
            "LogicalColumnReader",
            "LogicalColumnWriter",
            "ParquetInspector",
            "ParquetTuningAdvisor",
            "InProgressRows",
            "EstimatedInProgressBytes",
            "EstimatedMemoryBytes",
            "GetMetricsSnapshot",
            "Meter(\"ParquetSharpRust\")",
            "MemoryPool"
        })
        {
            Assert.Contains(coreType, content, StringComparison.Ordinal);
        }

        // Verify all relative markdown links resolve to existing files in the repository
        var linkMatches = Regex.Matches(content, @"\[[^\]]+\]\((?<target>[^)#\s]+)(?:#[^)]+)?\)");
        Assert.NotEmpty(linkMatches);

        var referencedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in linkMatches)
        {
            var target = match.Groups["target"].Value;
            if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var resolved = Path.GetFullPath(Path.Combine(root, target.Replace('/', Path.DirectorySeparatorChar)));
            Assert.True(File.Exists(resolved), $"llms.txt link target '{target}' does not exist at '{resolved}'.");
            referencedFiles.Add(resolved);
        }

        // Verify all docs/api/*.md files are indexed in llms.txt
        var apiDocsRoot = Path.Combine(root, "docs", "api");
        var allApiDocFiles = Directory.GetFiles(apiDocsRoot, "*.md", SearchOption.AllDirectories);
        Assert.NotEmpty(allApiDocFiles);
        foreach (var docFile in allApiDocFiles)
        {
            var fullDocPath = Path.GetFullPath(docFile);
            Assert.Contains(fullDocPath, referencedFiles);
        }
    }

    [Fact]
    public void CsprojConfiguresNuGetPackEntriesForSkillAndLlmsTxt()
    {
        var root = GetRepositoryRoot();
        var csprojPath = Path.Combine(root, "csharp", "ParquetSharpRust.csproj");
        var doc = XDocument.Load(csprojPath);

        var noneItems = doc.Descendants("None").ToList();

        var llmsItem = noneItems.FirstOrDefault(e =>
            string.Equals((string?)e.Attribute("Include"), @"..\llms.txt", StringComparison.Ordinal));
        Assert.NotNull(llmsItem);
        Assert.Equal("true", (string?)llmsItem!.Attribute("Pack"));
        Assert.Equal(@"\", (string?)llmsItem.Attribute("PackagePath"));

        var skillItem = noneItems.FirstOrDefault(e =>
            string.Equals((string?)e.Attribute("Include"), @"..\skills\parquetsharprust\SKILL.md", StringComparison.Ordinal));
        Assert.NotNull(skillItem);
        Assert.Equal("true", (string?)skillItem!.Attribute("Pack"));
        Assert.Equal(@"skills\parquetsharprust\SKILL.md", (string?)skillItem.Attribute("PackagePath"));
    }

    [Fact]
    public async System.Threading.Tasks.Task DotnetPackEmbedsSkillMarkdownAndLlmsTxtInNupkgArchive()
    {
        var root = GetRepositoryRoot();
        var csprojPath = Path.Combine(root, "csharp", "ParquetSharpRust.csproj");
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Name ?? "Release";
        var tempOutputDir = Path.Combine(Path.GetTempPath(), "psr-nupkg-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempOutputDir);

        try
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "dotnet",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = root
            };
            startInfo.ArgumentList.Add("pack");
            startInfo.ArgumentList.Add(csprojPath);
            startInfo.ArgumentList.Add("--no-build");
            startInfo.ArgumentList.Add("--no-restore");
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add(configuration);
            startInfo.ArgumentList.Add("-o");
            startInfo.ArgumentList.Add(tempOutputDir);
            startInfo.ArgumentList.Add("-p:UseDevelopmentNative=false");
            startInfo.ArgumentList.Add("--disable-build-servers");

            var lockFilePath = Path.Combine(Path.GetTempPath(), "psr-dotnet-pack-test.lock");
            FileStream? lockStream = null;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (lockStream == null)
            {
                try
                {
                    lockStream = new FileStream(
                        lockFilePath,
                        FileMode.OpenOrCreate,
                        FileAccess.ReadWrite,
                        FileShare.None);
                }
                catch (IOException) when (sw.Elapsed < TimeSpan.FromMinutes(2))
                {
                    await System.Threading.Tasks.Task.Delay(100);
                }
            }

            try
            {
                using var process = System.Diagnostics.Process.Start(startInfo)!;
                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                var stderrTask = process.StandardError.ReadToEndAsync();
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(60));
                await process.WaitForExitAsync(cts.Token);
                var stdout = await stdoutTask;
                var stderr = await stderrTask;

                Assert.True(
                    process.ExitCode == 0,
                    $"dotnet pack failed with exit code {process.ExitCode}.\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
            }
            finally
            {
                await lockStream.DisposeAsync();
            }

            var nupkgPath = Assert.Single(Directory.GetFiles(tempOutputDir, "*.nupkg"));
            using var archive = ZipFile.OpenRead(nupkgPath);

            var llmsEntry = archive.GetEntry("llms.txt");
            Assert.NotNull(llmsEntry);
            using (var reader = new StreamReader(llmsEntry!.Open()))
            {
                var packagedLlms = reader.ReadToEnd();
                var expectedLlms = File.ReadAllText(Path.Combine(root, "llms.txt"));
                Assert.Equal(expectedLlms, packagedLlms);
            }

            var skillEntry = archive.GetEntry("skills/parquetsharprust/SKILL.md");
            Assert.NotNull(skillEntry);
            using (var reader = new StreamReader(skillEntry!.Open()))
            {
                var packagedSkill = reader.ReadToEnd();
                var expectedSkill = File.ReadAllText(Path.Combine(root, "skills", "parquetsharprust", "SKILL.md"));
                Assert.Equal(expectedSkill, packagedSkill);
            }
        }
        finally
        {
            if (Directory.Exists(tempOutputDir))
            {
                Directory.Delete(tempOutputDir, recursive: true);
            }
        }
    }
}
