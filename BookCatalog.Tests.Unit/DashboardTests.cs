using System.Text.RegularExpressions;

namespace BookCatalog.Tests.Unit;

// Testează titlul dashboard-ului (BookCatalog.Gateway/wwwroot/index.html).
// Fișierul e copiat lângă teste la build (vezi BookCatalog.Tests.Unit.csproj, folderul Dashboard).
// Dacă titlul din index.html se schimbă fără să se schimbe și ExpectedTitle, testul pică
// și pipeline-ul nu face deploy.
public class DashboardTests
{
    private const string ExpectedTitle = "BookCatalog PAD";

    private static string ReadDashboard() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Dashboard", "index.html"));

    // 6. Titlul afișat în dashboard (<h1>) și cel din tab-ul browserului (<title>) sunt cele așteptate.
    [Test]
    public void Dashboard_Shows_Expected_Title()
    {
        var html = ReadDashboard();

        var tabTitle = Regex.Match(html, @"<title>(.*?)</title>", RegexOptions.Singleline).Groups[1].Value.Trim();
        Assert.That(tabTitle, Is.EqualTo(ExpectedTitle), "titlul din tab-ul browserului");

        // Textul din <h1>, fără insigna CI/CD (<span>) și fără emoji.
        var heading = Regex.Match(html, @"<h1>(.*?)</h1>", RegexOptions.Singleline).Groups[1].Value;
        heading = Regex.Replace(heading, @"<span.*?</span>", "", RegexOptions.Singleline);
        heading = heading.Replace("📚", "").Trim();
        Assert.That(heading, Is.EqualTo(ExpectedTitle), "titlul afișat în dashboard");
    }
}
