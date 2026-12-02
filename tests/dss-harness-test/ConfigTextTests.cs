using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;

namespace DssHarness.Tests;

/// <summary>What setting one value of a configuration's text writes, and that it changes nothing else of it.</summary>
public sealed class ConfigTextTests
{
    /// <summary>
    /// A member that is not there joins its object after the last one, on a line of its own, indented as that one is. The
    /// comma goes where the last one ends, before its comment, and one that is there already is not written twice.
    /// </summary>
    [Theory]
    [InlineData("""
        {
          // What is tested.
          "test": {
            "all": { "runner": "t" }, // the runner
            "linux": {
              "args": ["-q"] // quietly, as "a, b" /* does */
            }
          }
        }
        """, """
        {
          // What is tested.
          "test": {
            "all": { "runner": "t" }, // the runner
            "linux": {
              "args": ["-q"], // quietly, as "a, b" /* does */
              "shard": {
                "list": [
                  "--list"
                ]
              }
            }
          }
        }
        """)]
    [InlineData("""
        {
          "test": {
            "linux": {
              "args": ["-q"] /* one,
                                two */, // three

              // four
            }
          }
        }
        """, """
        {
          "test": {
            "linux": {
              "args": ["-q"] /* one,
                                two */, // three
              "shard": {
                "list": [
                  "--list"
                ]
              }

              // four
            }
          }
        }
        """)]
    public void A_member_joins_its_object_after_the_last(string before, string after)
        => Assert.Equal(after, Set(before, "test", "linux", "shard"));

    /// <summary>The members between the nearest object that is there and the value are made, in one that holds nothing but a comment too.</summary>
    [Theory]
    [InlineData("""
        {
          "test": {
            "all": { "runner": "t" }
          }
        }
        """, """
        {
          "test": {
            "all": { "runner": "t" },
            "linux": {
              "shard": {
                "list": [
                  "--list"
                ]
              }
            }
          }
        }
        """)]
    [InlineData("""
        {
          "test": { // nothing yet
          }
        }
        """, """
        {
          "test": {
            "linux": {
              "shard": {
                "list": [
                  "--list"
                ]
              }
            } // nothing yet
          }
        }
        """)]
    public void The_members_that_lead_to_it_are_made(string before, string after)
        => Assert.Equal(after, Set(before, "test", "linux", "shard"));

    /// <summary>What is there gives way whole, found whatever its case, and what is around it stays.</summary>
    [Theory]
    [InlineData("""
        {
          "test": {
            "linux": {
              "Shard": { // the old one
                "run": ["--only"]
              }, // after it
              "args": []
            }
          }
        }
        """, """
        {
          "test": {
            "linux": {
              "Shard": {
                "list": [
                  "--list"
                ]
              }, // after it
              "args": []
            }
          }
        }
        """)]
    [InlineData("""{ "test": { "linux": { "shard": { "run": [] }, "args": [] } } }""", """{ "test": { "linux": { "shard": {"list":["--list"]}, "args": [] } } }""")]
    [InlineData("""{ "test": { "linux": null } }""", """{ "test": { "linux": {"shard":{"list":["--list"]}} } }""")]
    public void What_is_there_gives_way_whole(string before, string after)
        => Assert.Equal(after, Set(before, "test", "linux", "shard"));

    /// <summary>An object on one line takes a member on that line, with no second comma where one is there.</summary>
    [Theory]
    [InlineData("""{ "test": { "linux": { "args": [] } } }""", """{ "test": { "linux": { "args": [], "shard": {"list":["--list"]} } } }""")]
    [InlineData("""{ "test": { "linux": { "args": [], } } }""", """{ "test": { "linux": { "args": [], "shard": {"list":["--list"]} } } }""")]
    [InlineData("""{"test":{"linux":{}}}""", """{"test":{"linux":{ "shard": {"list":["--list"]} }}}""")]
    [InlineData("""{ "test": { "linux": { /* none */ } } }""", """{ "test": { "linux": { "shard": {"list":["--list"]} /* none */ } } }""")]
    public void An_object_on_one_line_takes_a_member_on_it(string before, string after)
        => Assert.Equal(after, Set(before, "test", "linux", "shard"));

    /// <summary>It is written as its file is: its byte order mark kept, its lines ended and indented as the file's are.</summary>
    [Fact]
    public void It_is_written_as_its_file_is()
    {
        var before = "﻿{\r\n\t\"test\": {\r\n\t\t\"linux\": {\r\n\t\t\t\"args\": []\r\n\t\t}\r\n\t}\r\n}\r\n";

        Assert.Equal(
            "﻿{\r\n\t\"test\": {\r\n\t\t\"linux\": {\r\n\t\t\t\"args\": [],\r\n\t\t\t\"shard\": {\r\n\t\t\t\t\"list\": [\r\n\t\t\t\t\t\"--list\"\r\n\t\t\t\t]\r\n\t\t\t}\r\n\t\t}\r\n\t}\r\n}\r\n",
            Set(before, "test", "linux", "shard"));
    }

    /// <summary>An item of a list is reached by its place, and one that is not there is never made.</summary>
    [Fact]
    public void An_item_is_reached_by_its_place()
    {
        var before = Encoding.UTF8.GetBytes("""{ "projects": [{ "name": "a" }, { "name": "b" }] }""");

        static byte[] At(byte[] file, int item) => ConfigText.With(file, [new("projects"), new(null, item), new("test")], JsonValue.Create(1));

        Assert.Equal("""{ "projects": [{ "name": "a" }, { "name": "b", "test": 1 }] }""", Encoding.UTF8.GetString(At(before, 1)));
        Assert.Equal("The list has no item 2.", Assert.Throws<InvalidOperationException>(() => At(before, 2)).Message);
        Assert.Equal(
            "'test' is looked for in a StartArray.",
            Assert.Throws<InvalidOperationException>(() => ConfigText.With(before, [new("projects"), new("test")], JsonValue.Create(1))).Message);
    }

    private static string Set(string before, params string[] path)
        => Encoding.UTF8.GetString(ConfigText.With(
            Encoding.UTF8.GetBytes(before),
            [.. path.Select(member => new ConfigStep(member))],
            new JsonObject { ["list"] = new JsonArray("--list") }));
}
