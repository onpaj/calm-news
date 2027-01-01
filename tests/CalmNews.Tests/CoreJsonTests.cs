using System.Text.Json;
using CalmNews.Core;

namespace CalmNews.Tests;

public class CoreJsonTests
{
    // The database cannot store the NUL character, so an answer that holds one cannot be used.
    [Theory]
    [InlineData("""{"title":"a\u0000b"}""")]
    [InlineData("""{"a\u0000":"b"}""")]
    [InlineData("""{"title":"a\\\u0000"}""")]
    public void Escaped_nul_character_makes_the_json_unusable(string json) =>
        Assert.Throws<JsonException>(() => CoreJson.Parse<Dictionary<string, string>>(json));

    [Theory]
    [InlineData("""{"title":"Žluťoučký kůň"}""", "Žluťoučký kůň")]
    [InlineData("""{"title":"dva\nřádky \u010d"}""", "dva\nřádky č")]
    // A backslash followed by the text u0000, not a character.
    [InlineData("""{"title":"\\u0000"}""", "\\u0000")]
    public void Other_text_and_escapes_parse(string json, string expected) =>
        Assert.Equal(expected, CoreJson.Parse<Dictionary<string, string>>(json)["title"]);
}
