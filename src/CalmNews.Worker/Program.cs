namespace CalmNews.Worker;

// Not top-level statements: the tests see the internals of this project, and a second global Program would clash with the API's.
internal static class Program
{
    private static int Main()
    {
        Console.Error.WriteLine("The worker cannot talk to the server yet.");
        return 1;
    }
}
