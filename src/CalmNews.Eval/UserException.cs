namespace CalmNews.Eval;

/// <summary>Something the person at the keyboard can fix; shown without a stack trace.</summary>
public class UserException(string message) : Exception(message);
