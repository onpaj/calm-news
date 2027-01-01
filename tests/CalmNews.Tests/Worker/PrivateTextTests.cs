using System.Text.Json.Nodes;
using CalmNews.Worker;

namespace CalmNews.Tests.Worker;

public class PrivateTextTests
{
    private const string Email = "jana.testova@example.com";
    private const string Home = "/Users/jana";

    private static readonly PrivateText Private = new(Email, Home);

    [Theory]
    [InlineData("""{"a":"Napište na jana.testova@example.com."}""")]
    [InlineData("""{"a":"JANA.TESTOVA@EXAMPLE.COM"}""")]
    [InlineData("""{"a":"jana.testova\u0040example.com"}""")]
    [InlineData("""{"a":"\u006aana.testova@example.com"}""")]
    [InlineData("""{"a":"j a n a . t e s t o v a @ e x a m p l e . c o m"}""")]
    [InlineData("""{"a":"jana-testova (@) example, com"}""")]
    [InlineData("""{"a":"https://x.cz/?q=jana.testova%40example.com"}""")]
    [InlineData("""{"a":1,"b":[null,{"c":["ok","jana.testova@example.com"]}]}""")]
    [InlineData("""{"a":"Soubor /Users/jana/Documents/x.txt"}""")]
    [InlineData("""{"a":"\/USERS\/JANA"}""")]
    [InlineData("""{"a":"https://x.cz/?q=%2FUsers%2Fjana"}""")]
    public void Is_found_anywhere_in_an_answer(string answer) => Assert.True(Private.IsIn(JsonNode.Parse(answer)));

    [Theory]
    [InlineData("""{"a":"Vláda schválila rozpočet na rok 2027, schodek je 4 %.","b":[true,1.5,null]}""")]
    [InlineData("""{"a":"Jana Testová z úřadu řekla: „Example.com je jen příklad.“"}""")]
    [InlineData("""{"a":"Pište na info@example.com","b":"https://urad.cz/Users/jan?x=100%"}""")]
    [InlineData("""{"a":""}""")]
    [InlineData("{}")]
    public void Ordinary_answers_pass(string answer) => Assert.False(Private.IsIn(JsonNode.Parse(answer)));

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "/")]
    [InlineData(" ", "//")]
    [InlineData("a@b", "/me")]
    public void Empty_and_very_short_texts_are_not_guarded(string? email, string home)
    {
        const string text = "Více na https://urad.cz/me, a@b nebo ab";
        var privateText = new PrivateText(email, home);

        Assert.False(privateText.IsIn(text));
        Assert.Equal(text, privateText.Hide(text));
    }

    [Fact]
    public void Home_is_guarded_without_an_address()
    {
        var privateText = new PrivateText(null, Home + "/");

        Assert.True(privateText.IsIn("v /Users/jana"));
        Assert.False(privateText.IsIn(Email));
    }

    [Theory]
    [InlineData("Jana.Testova@example.com nemá přístup k /Users/jana/.claude", "[private] nemá přístup k [private]/.claude")]
    [InlineData("nic soukromého", "nic soukromého")]
    [InlineData("user jana.testova%40example.com", "[private]")]
    public void Is_hidden_in_messages(string message, string expected) => Assert.Equal(expected, Private.Hide(message));
}
