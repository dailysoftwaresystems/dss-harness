namespace DssHarness.Tests;

/// <summary>What C# code reads, by the tests of its own project: a file embedded under the name MSBuild gives it.</summary>
internal sealed class CSharpAffectedFixture : AffectedCodeFixture
{
    /// <inheritdoc/>
    public override string Language => "csharp";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("Sample.cs", "internal enum Size { Small }\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Code =>
    [
        ("tests/Reads.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <EmbeddedResource Include="../data/embedded.json" Link="Data/embedded.json" />
              </ItemGroup>
            </Project>
            """),
        ("tests/Root.cs", """
            using System.IO;

            public static class Root
            {
                public static string Read(string name) => File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), name));
            }
            """),
        ("tests/ReadTests.cs", """
            using System.IO;

            public class ReadTests
            {
                [Fact] public void ReadsPath() { File.ReadAllText(Path.Combine("data", "path.json")); }
                [Fact] public void ReadsHelper() { Root.Read("helper.json"); }
                [Fact] public void ReadsFolder() { Directory.GetFiles(Path.Combine("data", "folder")); }
                [Fact] public void ReadsPattern() { Directory.GetFiles("data/pattern", "*.txt"); }
                [Fact] public void ReadsEmbedded() { typeof(ReadTests).Assembly.GetManifestResourceStream("Reads.Data.embedded.json"); }
                [Fact] public void ReadsNothing() { }
            }
            """),
    ];

    /// <inheritdoc/>
    protected override string Test(string by) => $"tests/ReadTests.cs Reads{Named(by)}";
}

/// <summary>What a Razor component reads, by the C# test that makes it: a component for each way.</summary>
internal sealed class RazorAffectedFixture : AffectedCodeFixture
{
    /// <inheritdoc/>
    public override string Language => "razor";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("Sample.razor", "<p>small</p>\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Code =>
    [
        ("Cards/Cards.csproj", """
            <Project Sdk="Microsoft.NET.Sdk.Razor">
              <ItemGroup>
                <EmbeddedResource Include="../data/embedded.json" LogicalName="a-card" />
              </ItemGroup>
            </Project>
            """),
        ("Cards/Root.cs", """
            using System.IO;

            namespace Cards;

            public static class Root
            {
                public static string Read(string name) => File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), name));
            }
            """),
        ("Cards/ReadsPath.razor", "<p>@File.ReadAllText(Path.Combine(\"data\", \"path.json\"))</p>\n"),
        ("Cards/ReadsHelper.razor", "<p>@Root.Read(\"helper.json\")</p>\n"),
        ("Cards/ReadsFolder.razor", "<p>@Directory.GetFiles(Path.Combine(\"data\", \"folder\")).Length</p>\n"),
        ("Cards/ReadsPattern.razor", "@code {\n    private readonly string[] _files = Directory.GetFiles(\"data/pattern\", \"*.txt\");\n}\n"),
        ("Cards/ReadsEmbedded.razor", "<p>@(typeof(ReadsEmbedded).Assembly.GetManifestResourceStream(\"a-card\")!.Length)</p>\n"),
        ("Cards/ReadsNothing.razor", "<p>nothing</p>\n"),
        ("tests/CardTests.cs", """
            public class CardTests
            {
                [Fact] public void ReadsPath() { _ = new Cards.ReadsPath(); }
                [Fact] public void ReadsHelper() { _ = new Cards.ReadsHelper(); }
                [Fact] public void ReadsFolder() { _ = new Cards.ReadsFolder(); }
                [Fact] public void ReadsPattern() { _ = new Cards.ReadsPattern(); }
                [Fact] public void ReadsEmbedded() { _ = new Cards.ReadsEmbedded(); }
                [Fact] public void ReadsNothing() { _ = new Cards.ReadsNothing(); }
            }
            """),
    ];

    /// <inheritdoc/>
    protected override string Test(string by) => $"tests/CardTests.cs Reads{Named(by)}";
}

/// <summary>What C code reads, by the C++ tests that call it: a file <c>#embed</c> takes in is everything's of the file that does.</summary>
internal sealed class CAffectedFixture : AffectedCodeFixture
{
    /// <inheritdoc/>
    protected override bool Binds => true;

    /// <inheritdoc/>
    public override string Language => "c";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("sample.c", "int size(void) { return 1; }\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Code =>
    [
        ("src/read.h", """
            void read_named(const char *name);
            void reads_path(void);
            void reads_helper(void);
            void reads_folder(void);
            void reads_pattern(void);
            const unsigned char *reads_embedded(void);
            void reads_nothing(void);
            """),
        ("src/read.c", """
            #include "read.h"
            #include <dirent.h>
            #include <glob.h>
            #include <stdio.h>
            #include <stdlib.h>

            void read_named(const char *name) {
                char path[256];
                snprintf(path, sizeof path, "%s/%s", getenv("READ_FROM"), name);
                fopen(path, "r");
            }

            void reads_path(void) { fopen("data/" "path.json", "r"); }
            void reads_helper(void) { read_named("helper.json"); }
            void reads_folder(void) { opendir("data/folder"); }
            void reads_pattern(void) {
                glob_t found;
                glob("data/pattern/*.txt", 0, 0, &found);
            }
            void reads_nothing(void) {}
            """),
        ("src/embedded.c", """
            #include "read.h"

            static const unsigned char text[] = {
            #embed "../data/embedded.json"
            };

            const unsigned char *reads_embedded(void) { return text; }
            """),
        ("tests/read_test.cpp", """
            #include <gtest/gtest.h>

            extern "C" {
            #include "../src/read.h"
            }

            TEST(Reads, Path) { reads_path(); }
            TEST(Reads, Helper) { reads_helper(); }
            TEST(Reads, Folder) { reads_folder(); }
            TEST(Reads, Pattern) { reads_pattern(); }
            TEST(Reads, Embedded) { reads_embedded(); }
            TEST(Reads, Nothing) { reads_nothing(); }
            """),
    ];

    /// <inheritdoc/>
    protected override string Test(string by) => $"tests/read_test.cpp {Named(by)}";
}

/// <summary>What C++ code reads, by the tests that do, and by the one that calls what takes a file in with <c>#embed</c>.</summary>
internal sealed class CppAffectedFixture : AffectedCodeFixture
{
    /// <inheritdoc/>
    protected override bool Binds => true;

    /// <inheritdoc/>
    public override string Language => "cpp";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("sample.cpp", "int size() { return 1; }\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Code =>
    [
        ("tests/read.hpp", """
            #include <string>

            void read_named(const std::string& name);
            const unsigned char* embedded();
            """),
        ("tests/read.cpp", """
            #include "read.hpp"

            #include <filesystem>
            #include <fstream>

            void read_named(const std::string& name) { std::ifstream file(std::filesystem::current_path() / name); }
            """),
        ("tests/embedded.cpp", """
            #include "read.hpp"

            static const unsigned char text[] = {
            #embed "../data/embedded.json"
            };

            const unsigned char* embedded() { return text; }
            """),
        ("tests/read_test.cpp", """
            #include "read.hpp"

            #include <filesystem>
            #include <fstream>
            #include <glob.h>
            #include <gtest/gtest.h>

            namespace fs = std::filesystem;

            TEST(Reads, Path) { std::ifstream file(fs::path("data") / "path.json"); }
            TEST(Reads, Helper) { read_named("helper.json"); }
            TEST(Reads, Folder) {
                for (const auto& file : fs::directory_iterator("data/folder")) {
                    EXPECT_TRUE(file.exists());
                }
            }
            TEST(Reads, Pattern) { glob("data/pattern/*.txt", 0, nullptr, nullptr); }
            TEST(Reads, Embedded) { embedded(); }
            TEST(Reads, Nothing) {}
            """),
    ];

    /// <inheritdoc/>
    protected override string Test(string by) => $"tests/read_test.cpp {Named(by)}";
}

/// <summary>What JavaScript reads, by the tests that do, and by the one that calls what imports a file's value.</summary>
internal sealed class JavaScriptAffectedFixture : AffectedCodeFixture
{
    /// <inheritdoc/>
    protected override bool Binds => true;

    /// <inheritdoc/>
    public override string Language => "javascript";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("sample.js", "export const size = 1;\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Code => AffectedScripts.Reading("js");

    /// <inheritdoc/>
    protected override string Test(string by) => $"test/read.test.js {by}";
}

/// <summary>What TypeScript reads, as JavaScript does.</summary>
internal sealed class TypeScriptAffectedFixture : AffectedCodeFixture
{
    /// <inheritdoc/>
    protected override bool Binds => true;

    /// <inheritdoc/>
    public override string Language => "typescript";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("sample.ts", "export const size = 1;\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Code => AffectedScripts.Reading("ts");

    /// <inheritdoc/>
    protected override string Test(string by) => $"test/read.test.ts {by}";
}

/// <summary>What a Vue component reads, by the JavaScript test that mounts it: a component for each way.</summary>
internal sealed class VueAffectedFixture : AffectedCodeFixture
{
    /// <inheritdoc/>
    protected override bool Binds => true;

    /// <summary>None by what its files say: Vue's compiler alone tells what a component's code and template name (<see cref="VueSyncTests.AFileOfDataTheTemplateAloneNames_ChoosesTheTestThatMountsTheComponent"/>).</summary>
    protected override bool Embeds => false;

    /// <inheritdoc/>
    public override string Language => "vue";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("Sample.vue", "<template>\n  <p>small</p>\n</template>\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Code =>
    [
        AffectedScripts.Helper("src/read.js"),
        ("src/ReadsPath.vue", """
            <script setup>
            import fs from 'node:fs';
            import path from 'node:path';

            const text = fs.readFileSync(path.join('data', 'path.json'));
            </script>
            """),
        ("src/ReadsHelper.vue", """
            <script setup>
            import { read } from './read';

            const text = read('helper.json');
            </script>
            """),
        ("src/ReadsFolder.vue", """
            <script setup>
            import fs from 'node:fs';

            fs.readdirSync('data/folder');
            </script>
            """),
        ("src/ReadsPattern.vue", """
            <script>
            import { globSync } from 'glob';

            export default {
              data() { return { files: globSync('data/pattern/*.txt') }; },
            };
            </script>
            """),
        ("src/ReadsEmbedded.vue", """
            <script setup>
            import text from '../data/embedded.json';
            </script>

            <template>
              <p>{{ text }}</p>
            </template>
            """),
        ("src/ReadsNothing.vue", "<template>\n  <p>nothing</p>\n</template>\n"),
        ("test/cards.test.js", """
            import { mount } from '@vue/test-utils';
            import { test } from 'vitest';
            import ReadsEmbedded from '../src/ReadsEmbedded.vue';
            import ReadsFolder from '../src/ReadsFolder.vue';
            import ReadsHelper from '../src/ReadsHelper.vue';
            import ReadsNothing from '../src/ReadsNothing.vue';
            import ReadsPath from '../src/ReadsPath.vue';
            import ReadsPattern from '../src/ReadsPattern.vue';

            test('path', () => { mount(ReadsPath); });
            test('helper', () => { mount(ReadsHelper); });
            test('folder', () => { mount(ReadsFolder); });
            test('pattern', () => { mount(ReadsPattern); });
            test('embedded', () => { mount(ReadsEmbedded); });
            test('nothing', () => { mount(ReadsNothing); });
            """),
    ];

    /// <inheritdoc/>
    protected override string Test(string by) => $"test/cards.test.js {by}";
}

/// <summary>What Dart reads, by its tests: a Flutter asset under the key its package gives it.</summary>
internal sealed class DartAffectedFixture : AffectedCodeFixture
{
    /// <inheritdoc/>
    public override string Language => "dart";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("sample.dart", "const size = 1;\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Code =>
    [
        ("pubspec.yaml", "name: app\nflutter:\n  assets:\n    - data/embedded.json\n"),
        ("test/read.dart", """
            import 'dart:io';

            String read(String name) => File('${Directory.current.path}/$name').readAsStringSync();
            """),
        ("test/read_test.dart", """
            import 'dart:io';

            import 'package:flutter/services.dart';
            import 'package:glob/glob.dart';
            import 'package:path/path.dart' as path;
            import 'package:test/test.dart';

            import 'read.dart';

            void main() {
              test('path', () { File(path.join('data', 'path.json')).readAsStringSync(); });
              test('helper', () { read('helper.json'); });
              test('folder', () { Directory('data/folder').listSync(); });
              test('pattern', () { Glob('data/pattern/*.txt').listSync(); });
              test('embedded', () { rootBundle.loadString('packages/app/data/embedded.json'); });
              test('nothing', () {});
            }
            """),
    ];

    /// <inheritdoc/>
    protected override string Test(string by) => $"test/read_test.dart {by}";
}

/// <summary>What PHP reads, by its tests. Nothing holds another file in it but by its path.</summary>
internal sealed class PhpAffectedFixture : AffectedCodeFixture
{
    /// <inheritdoc/>
    public override string Language => "php";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("Sample.php", "<?php\n\nfunction size() { return 1; }\n");

    /// <inheritdoc/>
    protected override bool Embeds => false;

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Code =>
    [
        ("tests/Root.php", """
            <?php

            namespace Tests;

            final class Root
            {
                public static function read(string $name): string { return file_get_contents(getcwd() . '/' . $name); }
            }
            """),
        ("tests/ReadTest.php", """
            <?php

            namespace Tests;

            use PHPUnit\Framework\TestCase;

            final class ReadTest extends TestCase
            {
                public function testPath(): void { file_get_contents('data' . '/path.json'); }
                public function testHelper(): void { Root::read('helper.json'); }
                public function testFolder(): void { scandir('data/folder'); }
                public function testPattern(): void { glob('data/pattern/*.txt'); }
                public function testNothing(): void { }
            }
            """),
    ];

    /// <inheritdoc/>
    protected override string Test(string by) => $"tests/ReadTest.php test{Named(by)}";
}

/// <summary>What Python reads, by its tests. A file its packages hold is read by its path.</summary>
internal sealed class PythonAffectedFixture : AffectedCodeFixture
{
    /// <inheritdoc/>
    public override string Language => "python";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("sample.py", "SIZE = 1\n");

    /// <inheritdoc/>
    protected override bool Embeds => false;

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Code =>
    [
        ("reading.py", """
            from pathlib import Path


            def read(name):
                return (Path.cwd() / name).read_text()
            """),
        ("test_read.py", """
            import glob
            import os
            from pathlib import Path

            from reading import read


            def test_path():
                Path("data", "path.json").read_text()


            def test_helper():
                read("helper.json")


            def test_folder():
                os.listdir("data/folder")


            def test_pattern():
                glob.glob("data/pattern/*.txt")


            def test_nothing():
                pass
            """),
    ];

    /// <inheritdoc/>
    protected override string Test(string by) => $"test_read.py test_{by}";
}

/// <summary>The code that reads files in JavaScript's words, which are TypeScript's too.</summary>
internal static class AffectedScripts
{
    /// <summary>A helper at <paramref name="path"/>, which reads the file of a name from where the program runs.</summary>
    /// <param name="path">The helper's file.</param>
    public static (string Path, string Text) Helper(string path) => (path, """
        import fs from 'node:fs';
        import path from 'node:path';

        export function read(name) { return fs.readFileSync(path.join(process.cwd(), name)); }
        """);

    /// <summary>Tests that read files each in one way, with what they call.</summary>
    /// <param name="extension">The extension of each file, with no dot.</param>
    public static IReadOnlyList<(string Path, string Text)> Reading(string extension) =>
    [
        Helper($"test/read.{extension}"),
        ($"test/embedded.{extension}", """
            import text from '../data/embedded.json';

            export function embedded() { return text; }
            """),
        ($"test/read.test.{extension}", """
            import fs from 'node:fs';
            import path from 'node:path';
            import { globSync } from 'glob';
            import { test } from 'vitest';
            import { embedded } from './embedded';
            import { read } from './read';

            test('path', () => { fs.readFileSync(path.join('data', 'path.json')); });
            test('helper', () => { read('helper.json'); });
            test('folder', () => { fs.readdirSync('data/folder'); });
            test('pattern', () => { globSync('data/pattern/*.txt'); });
            test('embedded', () => { embedded(); });
            test('nothing', () => {});
            """),
    ];
}
