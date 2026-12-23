using System.Globalization;
using DssHarness.Core.Configuration;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>What a runner's console says of a run that ended well: every count it tells, whatever its tests printed.</summary>
public sealed partial class TestTallyTests
{
    private const string Sums = "0 measured; 0 filtered out; finished in 0.00s";

    /// <summary>
    /// A run that ended by itself, in each form its runner prints: what it was, the runner, its output, and how many passed,
    /// failed, were skipped, and are there, "-" one the runner says on no line.
    /// </summary>
    public static TheoryData<string, string, string, string> WholeRuns => new()
    {
        // VSTest's.
        { "all passed", "dotnet", "Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3, Duration: 12 ms - App.Tests.dll (net10.0)", "3, 0, 0, 3" },
        {
            "one failed, one skipped", "dotnet",
            "  Skipped App.Tests.Store.Asks [1 ms]\n  Failed App.Tests.Store.Loads [5 ms]\n  Error Message:\n   no\n\n"
                + "Failed!  - Failed:     1, Passed:     2, Skipped:     1, Total:     4, Duration: 12 ms - App.Tests.dll (net10.0)",
            "2, 1, 1, 4"
        },
        {
            "of two projects, one failed with no stack", "dotnet",
            "Test run for /w/A.Tests.dll (.NETCoreApp,Version=v10.0)\nTest run for /w/B.Tests.dll (.NETCoreApp,Version=v10.0)\n  Failed A.Tests.Slow [100 ms]\n  Error Message:\n"
                + "   Test 'Slow' timed out after 100ms\n\nFailed!  - Failed:     1, Passed:     5, Skipped:     0, Total:     6, Duration: 1 s - A.Tests.dll (net10.0)\n"
                + "Passed!  - Failed:     0, Passed:     9, Skipped:     0, Total:     9, Duration: 1 s - B.Tests.dll (net10.0)",
            "14, 1, 0, 15"
        },
        {
            "of two projects one after the other, one failed with no stack, none announced", "dotnet",
            "  Failed A.Tests.Slow [100 ms]\n  Error Message:\n   Test 'Slow' timed out after 100ms\n\n"
                + "Failed!  - Failed:     1, Passed:     5, Skipped:     0, Total:     6, Duration: 1 s - A.Tests.dll (net10.0)\n"
                + "Passed!  - Failed:     0, Passed:     9, Skipped:     0, Total:     9, Duration: 1 s - B.Tests.dll (net10.0)",
            "14, 1, 0, 15"
        },
        {
            "of two projects at once, one summed inside the other's failure", "dotnet",
            "Test run for C:\\w\\A.Tests.dll (.NETCoreApp,Version=v10.0)\nTest run for C:\\w\\B.Tests.dll (.NETCoreApp,Version=v10.0)\n  Failed A.Tests.Loads [5 ms]\n  Error Message:\n   no\n"
                + "Passed!  - Failed:     0, Passed:     9, Skipped:     0, Total:     9, Duration: 1 s - B.Tests.dll (net10.0)\n  Stack Trace:\n     at A.Tests.Loads() in C:\\w\\A.cs:line 3\n\n"
                + "Failed!  - Failed:     1, Passed:     5, Skipped:     0, Total:     6, Duration: 1 s - A.Tests.dll (net10.0)",
            "14, 1, 0, 15"
        },
        {
            "one assembly for two frameworks", "dotnet",
            "Test run for /w/net9.0/A.Tests.dll (.NETCoreApp,Version=v9.0)\nPassed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3, Duration: 1 s - A.Tests.dll (net9.0)\n"
                + "Test run for /w/net10.0/A.Tests.dll (.NETCoreApp,Version=v10.0)\nPassed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3, Duration: 1 s - A.Tests.dll (net10.0)",
            "6, 0, 0, 6"
        },
        {
            "one of two assemblies had no test the filter matched", "dotnet",
            "No test matches the given testcase filter `Loads` in /w/Lib.Tests.dll\n"
                + "Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3, Duration: 12 ms - App.Tests.dll (net10.0)",
            "3, 0, 0, 3"
        },
        { "none matched", "dotnet", "No test matches the given testcase filter `Loads` in /w/Lib.Tests.dll", "0, 0, 0, 0" },
        {
            "failed by a message, every test passed", "dotnet",
            "  Passed App.Tests.Store.Loads [1 ms]\n\nTest Run Failed.\nTotal tests: 1\n     Passed: 1\n Total time: 0.5 Seconds",
            "1, 0, 0, 1"
        },
        {
            "a test printed a summary of its own", "dotnet",
            "  Failed App.Tests.Runs.ASuite [5 ms]\n  Error Message:\n   no\n\nit is\n  Stack Trace:\n     at App.Tests.Runs.ASuite() in /w/Runs.cs:line 3\n  Standard Output Messages:\n running it\n"
                + " Passed!  - Failed:     0, Passed:     9, Skipped:     0, Total:     9, Duration: 1 ms - Inner.dll (net10.0)\n\n"
                + "Failed!  - Failed:     1, Passed:     2, Skipped:     0, Total:     3, Duration: 12 ms - App.Tests.dll (net10.0)",
            "2, 1, 0, 3"
        },

        // Microsoft's testing platform's.
        {
            "one of two applications ran no test", "dotnet",
            "Exit code: 8\n  Standard output: none\n\nTest run summary: Failed!\n  /w/App.Tests.dll (net10.0|x64) passed (1s 200ms)\n"
                + "  /w/Lib.Tests.dll (net10.0|x64) Zero tests ran (80ms)\n\n  error: 1\n\n  total: 6\n  failed: 0\n  succeeded: 6\n  skipped: 0\n  duration: 1s 300ms",
            "6, 0, 0, 6"
        },
        { "none matched, on the platform", "dotnet", "Exit code: 8\n\nTest run summary: Zero tests ran\n  error: 1\n\n  total: 0\n  failed: 0\n  succeeded: 0\n  skipped: 0\n  duration: 80ms", "0, 0, 0, 0" },
        { "fewer than were asked for", "dotnet", "Exit code: 9\n\nTest run summary: Failed!\n  error: 1\n\n  total: 3\n  failed: 0\n  succeeded: 3\n  skipped: 0\n  duration: 80ms", "3, 0, 0, 3" },
        { "too little covered", "dotnet", "Exit code: 14\n\nTest run summary: Failed!\n  error: 1\n\n  total: 3\n  failed: 0\n  succeeded: 3\n  skipped: 0\n  duration: 80ms", "3, 0, 0, 3" },
        {
            "one passed as it was run again", "dotnet",
            "failed App.Tests.Store.Loads (2ms)\n  no\n\nTest run summary: Passed! - /w/App.Tests.dll (net10.0|x64)\n  total: 3 (+1 retried)\n  failed: 0\n  succeeded: 3\n  skipped: 0\n  duration: 208ms",
            "3, 0, 0, 3"
        },
        {
            "one passed as it was run again, in the platform's later words", "dotnet",
            "failed App.Tests.Store.Loads (2ms)\n  no\n\nTest run summary: Passed!\n  total: 3\n  failed: 0\n  succeeded: 2\n  skipped: 1\n"
                + "  flaky: 1 (passed after retry)\n  retried: 1 test(s), 1 extra run(s)\n  duration: 208ms",
            "2, 0, 1, 3"
        },

        // GoogleTest's.
        {
            "one failed, one skipped", "build/store_tests",
            "[==========] Running 3 tests from 1 test suite.\n[ RUN      ] S.A\n[       OK ] S.A (0 ms)\n[ RUN      ] S.B\n/w/s.cc:3: Failure\nno\n[  FAILED  ] S.B (0 ms)\n"
                + "[ RUN      ] S.C\n[  SKIPPED ] S.C (0 ms)\n[==========] 3 tests from 1 test suite ran. (1 ms total)\n[  PASSED  ] 1 test.\n[  SKIPPED ] 1 test, listed below:\n"
                + "[  SKIPPED ] S.C\n[  FAILED  ] 1 test, listed below:\n[  FAILED  ] S.B\n\n 1 FAILED TEST",
            "1, 1, 1, 3"
        },
        {
            "none matched", "build/store_tests",
            "Note: Google Test filter = Nope*\n[==========] Running 0 tests from 0 test suites.\n[==========] 0 tests from 0 test suites ran. (0 ms total)\n[  PASSED  ] 0 tests.",
            "0, 0, 0, 0"
        },
        { "brief, all passed", "build/store_tests", "[==========] 3 tests from 1 test suite ran. (1 ms total)\n[  PASSED  ] 3 tests.", "3, 0, 0, 3" },
        {
            "a test printed ends of others", "build/store_tests",
            "[==========] Running 1 test from 1 test suite.\n[ RUN      ] S.A\n[       OK ] Fake.X (0 ms)\n[  FAILED  ] Fake.Y (0 ms)\n[       OK ] S.A (0 ms)\n"
                + "[==========] 1 test from 1 test suite ran. (1 ms total)\n[  PASSED  ] 1 test.",
            "1, 0, 0, 1"
        },

        // CTest's.
        {
            "one passed, one skipped, one disabled", "ctest",
            "    Start 1: a\n1/3 Test #1: a ................   Passed    0.01 sec\n    Start 2: b\n2/3 Test #2: b ................***Skipped   0.01 sec\n"
                + "    Start 3: c\n3/3 Test #3: c ................***Not Run (Disabled)   0.00 sec\n\n100% tests passed out of 3\n\nTotal Test time (real) =   0.02 sec",
            "1, 0, 2, 3"
        },
        { "none matched", "ctest", "Test project /w/build\nNo tests were found!!!", "0, 0, 0, 0" },
        {
            "a directory with no test between two others", "ctest",
            "Test project /w/a\n    Start 1: a\n1/1 Test #1: a ................   Passed    0.01 sec\nTotal Test time (real) =   0.01 sec\nTest project /w/b\nNo tests were found!!!\n"
                + "Test project /w/c\n    Start 1: c\n1/1 Test #1: c ................***Failed    0.01 sec\nTotal Test time (real) =   0.01 sec",
            "1, 1, 0, 2"
        },

        // go test's, which quiet says no total, nor which passed.
        { "quiet, all passed", "go", "ok  \texample.com/a\t0.004s\n?   \texample.com/b\t[no test files]", "-, 0, -, -" },
        { "none matched", "go", "testing: warning: no tests to run\nPASS\nok  \texample.com/a\t0.002s [no tests to run]", "0, 0, 0, 0" },
        {
            "quiet, a subtest failed beside one that passed", "go",
            "--- FAIL: TestA (0.00s)\n    --- PASS: TestA/one (0.00s)\n    --- FAIL: TestA/two (0.00s)\n        a_test.go:9: no\nFAIL\nFAIL\texample.com/a\t0.1s\nFAIL",
            "-, 2, -, -"
        },
        {
            "quiet, a package that passed and leaked", "go",
            "--- FAIL: TestA (0.00s)\n    a_test.go:9: no\nFAIL\nFAIL\texample.com/a\t0.003s\nPASS\ngoleak: Errors on successful test run: found unexpected goroutines:\nexit status 1\nFAIL\texample.com/b\t0.4s\nFAIL",
            "-, 1, -, -"
        },
        {
            "a package that passed and leaked", "go",
            "=== RUN   TestA\n--- PASS: TestA (0.00s)\nPASS\ngoleak: Errors on successful test run: found unexpected goroutines:\nexit status 1\nFAIL\texample.com/b\t0.4s\nFAIL",
            "1, 0, 0, 1"
        },
        { "a test printed the end of another", "go", "=== RUN   TestPrints\n--- FAIL: TestFake (0.00s)\n--- PASS: TestPrints (0.00s)\nPASS\nok  \texample.com/a\t0.1s", "1, 0, 0, 1" },
        { "quiet, a test printed the end of another", "go", "--- FAIL: TestFake (0.00s)\nPASS\nok  \texample.com/a\t0.1s", "-, 0, -, -" },

        // cargo test's.
        { "quiet, one ignored", "cargo", "running 3 tests\n.i.\ntest result: ok. 2 passed; 0 failed; 1 ignored; " + Sums, "2, 0, 1, 3" },
        { "none matched", "cargo", "running 0 tests\n\ntest result: ok. 0 passed; 0 failed; 0 ignored; 0 measured; 4 filtered out; finished in 0.00s", "0, 0, 0, 0" },
        {
            "shuffled, each with how long it took", "cargo",
            "running 2 tests (shuffle seed: 71)\ntest a ... ok <0.002s>\ntest b ... FAILED <0.001s>\n\nfailures:\n\nfailures:\n    b\n\ntest result: FAILED. 1 passed; 1 failed; 0 ignored; " + Sums,
            "1, 1, 0, 2"
        },
        {
            "told to stop at the first failure", "cargo",
            "running 5 tests\ntest a ... ok\ntest b ... FAILED\n\nfailures:\n\nfailures:\n    b\n\ntest result: FAILED. 1 passed; 1 failed; 0 ignored; " + Sums,
            "1, 1, 0, 5"
        },
        { "a benchmark", "cargo", "running 1 test\ntest b ... bench:           5.21 ns/iter (+/- 0.10)\n\ntest result: ok. 0 passed; 0 failed; 0 ignored; 1 measured; 0 filtered out; finished in 1.21s", "1, 0, 0, 1" },
        { "a test printed ends of others", "cargo", "running 1 test\ntest tests/ui/a.rs ... ok\ntest ui ... ok\n\ntest result: ok. 1 passed; 0 failed; 0 ignored; " + Sums, "1, 0, 0, 1" },

        // dart test's.
        { "compact, all passed", "dart", "\r00:00 +0: loading test/a_test.dart   \r00:01 +0: test/a_test.dart: adds     \r00:02 +3: All tests passed!        ", "3, 0, 0, 3" },
        { "compact, one skipped", "dart", "\r00:00 +0: test/a_test.dart: adds\r00:02 +2 ~1: 1 skipped test.      \n\r00:02 +2 ~1: All other tests passed!    ", "2, 0, 1, 3" },
        {
            "compact, one failed", "dart",
            "\r00:00 +0: test/a_test.dart: adds\r00:01 +0 -1: test/a_test.dart: adds [E]     \n  Expected: <1>\n    Actual: <2>\n  test/a_test.dart 5:3  main.<fn>\n\n"
                + "To run this test again: dart test test/a_test.dart\n\r00:01 +1 -1: Some tests failed.     ",
            "1, 1, 0, 2"
        },
        {
            "one passed as it was run again", "dart",
            "00:00 +0: test/a_test.dart: shaky\n00:00 +0: test/a_test.dart: shaky [E] (attempt 1 of 3)\n  no\n  test/a_test.dart 5:3  main.<fn>\n00:01 +1: All tests passed! (1 flaky)",
            "1, 0, 0, 1"
        },
        {
            "two compact runs, the first red", "dart",
            "\r00:00 +0: loading test/a_test.dart  \r00:01 +0 -1: Some tests failed.   \n\r00:00 +0: loading test/b_test.dart  \r00:01 +2: All tests passed!   ",
            "2, 1, 0, 3"
        },
        {
            "two compact runs, the second of no test", "dart",
            "\r00:00 +0: loading test/a_test.dart  \r00:01 +2: All tests passed!   \n\r00:00 +0: loading test/b_test.dart  \rNo tests ran.   ",
            "2, 0, 0, 2"
        },
        { "all skipped", "dart", "00:00 +0 ~2: All tests skipped.", "0, 0, 2, 2" },
        { "none matched", "dart", "00:00 +0: loading test/a_test.dart\nNo tests ran.", "0, 0, 0, 0" },
        {
            "two runs", "dart",
            "00:00 +0: loading test/a_test.dart\n00:00 +0: test/a_test.dart: adds\n00:01 +2: All tests passed!\n"
                + "00:00 +0: loading test/b_test.dart\n00:00 +0: test/b_test.dart: folds\n00:01 +1 ~1: All tests passed!",
            "3, 0, 1, 4"
        },

        // jest's.
        {
            "all passed, a worker ended by force", "jest",
            "A worker process has failed to exit gracefully and has been force exited. This is likely caused by tests leaking due to improper teardown.\nTest Suites: 1 passed, 1 total\nTests:       3 passed, 3 total",
            "3, 0, 0, 3"
        },
        { "none matched", "jest", "Test Suites: 1 skipped, 0 of 1 total\nTests:       3 skipped, 3 total", "0, 0, 3, 3" },
        { "no test file", "jest", "No tests found, exiting with code 1", "0, 0, 0, 0" },
        {
            "a test logged a summary", "jest",
            "  console.log\n    Test Suites: 1 passed, 1 of 3 total\n    Tests:       9 passed, 9 total\n\nTest Suites: 1 failed, 1 passed, 2 total\nTests:       1 failed, 2 passed, 3 total",
            "2, 1, 0, 3"
        },

        // vitest's.
        {
            "all passed, a worker that would not end", "vitest",
            " Test Files  1 passed (1)\n      Tests  3 passed (3)\n[vitest-pool]: Timeout terminating forks worker for test files /w/a.test.ts.\n[vitest-pool]: Failed to terminate forks worker for test files /w/a.test.ts.",
            "3, 0, 0, 3"
        },
        { "a set-up failed, its tests skipped", "vitest", " Test Files  1 failed | 1 passed (2)\n      Tests  2 passed | 2 skipped (4)", "2, 0, 2, 4" },
        { "a file with no test", "vitest", " Test Files  1 failed (1)\n      Tests  no tests", "0, 0, 0, 0" },
        { "no test file", "vitest", "No test files found, exiting with code 1", "0, 0, 0, 0" },
        { "a test logged a summary", "vitest", "stdout | a.test.ts > prints\nTests  9 passed (9)\n\n Test Files  1 passed (1)\n      Tests  1 passed (1)", "1, 0, 0, 1" },
    };

    /// <summary>
    /// A run that ended by itself is told as its runner says it, and as cut short by nothing: whatever failed beside its
    /// tests, however its tests were run again, and whatever they printed in the runner's own form. Red where one is told
    /// untold, or a printed line is counted.
    /// </summary>
    [Theory]
    [MemberData(nameof(WholeRuns))]
    public void ARunThatEndedWell_IsToldWhole(string run, string runner, string printed, string expected)
    {
        var counts = Counts(printed.Split('\n'), runner, ended: true);
        var told = string.Join(", ", new[] { counts.Passed, counts.Failed, counts.Skipped, counts.Total }.Select(count => count?.ToString(CultureInfo.InvariantCulture) ?? "-"));

        Assert.True((expected, null) == (told, counts.Cut), $"{runner}, {run}: {told}, cut: {counts.Cut ?? "no"}");
    }

    /// <summary>What a run prints in which a test ran the runner itself, its lines printed as they are; or in which a program's death cannot be told from that.</summary>
    public static TheoryData<string, string, string> RunsWithAnother => new()
    {
        {
            "a program that names its tests", "build/store_tests",
            "[==========] Running 2 tests from 1 test suite.\n[ RUN      ] R.A\n[==========] Running 1 test from 1 test suite.\n[ RUN      ] I.X\n[  FAILED  ] I.X (0 ms)\n"
                + "[==========] 1 test from 1 test suite ran. (0 ms total)\n[  PASSED  ] 0 tests.\n[       OK ] R.A (4 ms)\n[ RUN      ] R.B\n[       OK ] R.B (0 ms)\n"
                + "[==========] 2 tests from 1 test suite ran. (5 ms total)\n[  PASSED  ] 2 tests."
        },
        {
            "a brief program", "build/store_tests",
            "[==========] Running 1 test from 1 test suite.\n[ RUN      ] R.A\n[==========] 1 test from 1 test suite ran. (0 ms total)\n[  PASSED  ] 1 test.\n[       OK ] R.A (1 ms)\n"
                + "[==========] 1 test from 1 test suite ran. (5 ms total)\n[  PASSED  ] 1 test."
        },
        {
            "a program of no test", "build/store_tests",
            "[==========] Running 1 test from 1 test suite.\n[ RUN      ] R.A\n[==========] Running 0 tests from 0 test suites.\n[==========] 0 tests from 0 test suites ran. (0 ms total)\n"
                + "[  PASSED  ] 0 tests.\n[       OK ] R.A (1 ms)\n[==========] 1 test from 1 test suite ran. (5 ms total)\n[  PASSED  ] 1 test."
        },
        {
            "a go test that names its tests", "go",
            "=== RUN   TestRuns\n=== RUN   TestInner\n--- FAIL: TestInner (0.00s)\nFAIL\nFAIL\texample.com/inner\t0.002s\nFAIL\n--- PASS: TestRuns (0.10s)\nPASS\nok  \texample.com/a\t0.1s"
        },
        { "a quiet go test", "go", "=== RUN   TestRuns\nok  \texample.com/inner\t0.002s\n--- PASS: TestRuns (0.10s)\nPASS\nok  \texample.com/a\t0.1s" },
        { "a go test that was not built", "go", "=== RUN   TestRuns\nFAIL\texample.com/inner [build failed]\nFAIL\n--- PASS: TestRuns (0.10s)\nPASS\nok  \texample.com/a\t0.1s" },
        { "a go test that died", "go", "=== RUN   TestRuns\nFAIL\texample.com/inner\t0.002s\nFAIL\n--- PASS: TestRuns (0.10s)\nPASS\nok  \texample.com/a\t0.1s" },
        {
            "a go test, of a test set aside before", "go",
            "=== RUN   TestRuns\n=== PAUSE TestRuns\n=== CONT  TestRuns\n=== RUN   TestInner\n--- PASS: TestInner (0.00s)\nPASS\n--- PASS: TestRuns (0.10s)\nPASS\nok  \texample.com/a\t0.1s"
        },
        { "itself", "go", "=== RUN   TestRuns\n=== RUN   TestRuns\n--- FAIL: TestRuns (0.00s)\nFAIL\n--- PASS: TestRuns (0.10s)\nPASS\nok  \texample.com/a\t0.1s" },
        {
            "a cargo test", "cargo",
            "running 2 tests\nrunning 1 test\ntest inner ... ok\n\ntest result: ok. 1 passed; 0 failed; 0 ignored; " + Sums + "\ntest runs ... ok\ntest keeps ... ok\n\ntest result: ok. 2 passed; 0 failed; 0 ignored; " + Sums
        },
        { "a cargo test that aborted", "cargo", "running 2 tests\nrunning 1 test\ntest runs ... ok\ntest keeps ... ok\n\ntest result: ok. 2 passed; 0 failed; 0 ignored; " + Sums },
        {
            "a result, beside a program that died", "cargo",
            "running 2 tests\ntest a ... ok\nerror: test failed, to rerun pass `--lib`\nrunning 3 tests\ntest result: ok. 9 passed; 0 failed; 0 ignored; " + Sums
                + "\ntest b ... ok\ntest c ... ok\ntest d ... ok\n\ntest result: ok. 3 passed; 0 failed; 0 ignored; " + Sums
        },
        { "a result as its own program's", "cargo", "running 1 test\ntest result: ok. 1 passed; 0 failed; 0 ignored; " + Sums + "\ntest prints ... ok\n\ntest result: ok. 1 passed; 0 failed; 0 ignored; " + Sums },
        {
            "a dart test", "dart",
            "00:00 +0: test/a_test.dart: runs\n00:00 +0: loading test/i_test.dart\n00:01 +9: All tests passed!\n00:03 +1: test/a_test.dart: keeps\n00:03 +2: All tests passed!"
        },
        { "a dart test that never ended", "dart", "00:00 +4: test/a_test.dart: runs\n00:00 +0: test/i_test.dart: hangs\n00:03 +5: All tests passed!" },
        {
            "a dotnet test of the testing platform, in its message", "dotnet",
            "  Failed App.Tests.Runs.ASuite [5 ms]\n  Error Message:\n   it said:\n\nTest run summary: Failed! - /w/Inner.dll (net10.0|x64)\n  total: 13\n  failed: 4\n  succeeded: 9\n  skipped: 0\n"
                + "  duration: 1ms\n  Stack Trace:\n     at App.Tests.Runs.ASuite() in /w/Runs.cs:line 3\n\nFailed!  - Failed:     1, Passed:     2, Skipped:     0, Total:     3, Duration: 12 ms - App.Tests.dll (net10.0)"
        },
        {
            "a cargo test told to stop, in a program that summed", "cargo",
            "running 5 tests\ntest result: FAILED. 1 passed; 1 failed; 0 ignored; " + Sums + "\ntest a ... ok\n\ntest result: ok. 5 passed; 0 failed; 0 ignored; " + Sums
        },
        {
            "a dotnet test, in its message", "dotnet",
            "  Failed App.Tests.Runs.ASuite [5 ms]\n  Error Message:\n   it said:\n\nFailed!  - Failed:     4, Passed:     9, Skipped:     0, Total:    13, Duration: 1 ms - Inner.dll (net10.0)\n"
                + "  Stack Trace:\n     at App.Tests.Runs.ASuite() in /w/Runs.cs:line 3\n\nFailed!  - Failed:     1, Passed:     2, Skipped:     0, Total:     3, Duration: 12 ms - App.Tests.dll (net10.0)"
        },
        {
            "a dotnet test, in its message, which no stack follows", "dotnet",
            "Test run for /w/App.Tests.dll (.NETCoreApp,Version=v10.0)\n  Failed App.Tests.Runs.ASuite [5 ms]\n  Error Message:\n   it said:\n\nFailed!  - Failed:     4, Passed:     9, Skipped:     0, Total:    13, Duration: 1 ms - Inner.dll (net10.0)\n\n"
                + "Failed!  - Failed:     1, Passed:     2, Skipped:     0, Total:     3, Duration: 12 ms - App.Tests.dll (net10.0)"
        },
    };

    /// <summary>
    /// Where a line of a run comes while a test is open nothing tells which lines are the runner's own: no count is told,
    /// all for that one reason, and the digest of what was read says it once. Red where a count of such a run is told.
    /// </summary>
    [Theory]
    [MemberData(nameof(RunsWithAnother))]
    public void ARunATestPrinted_LeavesEveryCountUntold_ForOneReason(string printedBy, string runner, string printed)
    {
        var lines = printed.Split('\n');
        var counts = Counts(lines, runner, ended: true);

        Assert.True((counts.Passed, counts.Failed, counts.Skipped, counts.Total, counts.Cut) == (null, null, null, null, null), $"{runner}, {printedBy}: {Said(counts)}");
        Assert.Equal(["failed", "passed", "skipped", "total"], counts.Untold.Keys.Order(StringComparer.Ordinal));
        Assert.All(counts.Untold.Values, why => Assert.Equal(TestTally.OwnRun, why));

        var digest = ResultParsersTests.Digested(lines, PhaseParsers.ForTests(new HarnessConfig(), runner, null))!;

        Assert.Equal(TestTally.OwnRun, Assert.Single(digest.Diagnostics, diagnostic => diagnostic.Severity == "note").Message);
    }
}
