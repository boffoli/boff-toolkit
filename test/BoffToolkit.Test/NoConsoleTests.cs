using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BoffToolkit.Configuration.JsonSettings.Core;
using BoffToolkit.Scheduling.HttpCalls;
using Newtonsoft.Json;

namespace BoffToolkit.Test {
    /// <summary>
    /// BRS-BTK-POST-5: nothing in the package writes to the console. The JSON validator has no verbose mode, an HTTP call
    /// that cannot read its answer throws without printing it, and the configuration is given as text by
    /// <see cref="ConfigurationManager.ToJson"/> instead of being printed.
    /// </summary>
    public class NoConsoleTests {
        private static readonly Regex ConsoleUse = new(@"\bConsole\s*\.", RegexOptions.Compiled);

        [Fact]
        public void No_source_file_of_the_package_uses_the_console() {
            var package = Path.Combine(RepositoryRoot(), "src", "BoffToolkit");
            var sources = Directory.EnumerateFiles(package, "*.cs", SearchOption.AllDirectories)
                .Where(path => !IsBuildOutput(package, path))
                .ToList();
            Assert.NotEmpty(sources);

            var uses = new List<string>();
            foreach (var path in sources) {
                var lines = File.ReadAllLines(path);
                for (var i = 0; i < lines.Length; i++) {
                    if (ConsoleUse.IsMatch(lines[i])) {
                        uses.Add($"{Path.GetRelativePath(package, path)}:{i + 1}: {lines[i].Trim()}");
                    }
                }
            }

            Assert.True(uses.Count == 0, "the package writes to the console:" + Environment.NewLine + string.Join(Environment.NewLine, uses));
        }

        [Fact]
        public void ToJson_gives_the_configuration_as_indented_json() {
            var manager = new ConfigurationManager();
            manager.AddJsonStream("{\"Pools\":{\"Size\":\"4\",\"Idle\":\"00:05:00\"},\"Name\":\"node\"}");

            Assert.Throws<InvalidOperationException>(() => manager.ToJson()); // not built yet
            manager.Build();
            var json = manager.ToJson();

            var values = JsonConvert.DeserializeObject<Dictionary<string, string>>(json)!;
            Assert.Equal(new Dictionary<string, string> {
                ["Pools:Size"] = "4",
                ["Pools:Idle"] = "00:05:00",
                ["Name"] = "node",
            }, values);
            Assert.Equal(JsonConvert.SerializeObject(values, Formatting.Indented), json);
            Assert.Contains("\n  \"", json, StringComparison.Ordinal); // indented
        }

        [Fact]
        public async Task An_http_call_whose_answer_is_not_json_throws_with_the_reader_exception_inside() {
            await using var server = LoopbackServer.Start("{ not json");
            var call = HttpCallFactory.CreateGetCall<Dictionary<string, int>>(server.Url + "broken");

            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => Task.Run(() => call.Execute()));

            Assert.Equal("Error during JSON deserialization.", thrown.Message);
            Assert.IsType<JsonReaderException>(thrown.InnerException);
        }

        /// <summary>The folder of the repository: the first one above the tests' output that holds src/BoffToolkit.</summary>
        private static string RepositoryRoot() {
            for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent) {
                if (File.Exists(Path.Combine(folder.FullName, "src", "BoffToolkit", "BoffToolkit.csproj"))) {
                    return folder.FullName;
                }
            }
            throw new DirectoryNotFoundException("src/BoffToolkit not found above " + AppContext.BaseDirectory);
        }

        private static bool IsBuildOutput(string package, string path) {
            var first = Path.GetRelativePath(package, path).Split(Path.DirectorySeparatorChar)[0];
            return first is "bin" or "obj";
        }
    }
}
