namespace Bahamut.Contracts.Messaging;

/// <summary>NATS wildcard semantics: "*" matches one token, "&gt;" matches one or more trailing tokens.</summary>
public static class SubjectMatcher
{
    public static bool Matches(string pattern, string subject)
    {
        var p = pattern.Split('.');
        var s = subject.Split('.');
        for (var i = 0; i < p.Length; i++)
        {
            if (p[i] == ">")
            {
                return s.Length > i;
            }

            if (i >= s.Length || (p[i] != "*" && p[i] != s[i]))
            {
                return false;
            }
        }

        return p.Length == s.Length;
    }

    public static bool MatchesAny(IEnumerable<string> patterns, string subject) =>
        patterns.Any(p => Matches(p, subject));
}
