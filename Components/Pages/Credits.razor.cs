namespace multi_class_race_dashboard.Components.Pages;

/// <summary>Names the photographers behind the pictures in <c>wwwroot/images/menu</c>. Replacing a picture means updating its entry here.</summary>
public partial class Credits
{
    private const string LicenseUrl = "https://unsplash.com/license";

    private sealed record Photo(string Picture, string PlaceKey, string Title, string Author, string User, string Id)
    {
        public string Url => $"https://unsplash.com/photos/{Id}";

        public string AuthorUrl => $"https://unsplash.com/@{User}";
    }

    private static readonly Photo[] Photos =
    [
        new("championship", "nav.championship", "Race car speeding at Le Mans", "Benoît Deschasaux", "benowa", "JTwttxlB0Xo"),
        new("career", "career.title", "Race car driver in golden light", "Mathias Dargnat", "mathiasdargnat", "ZD2JUga2rAg"),
        new("quick-race", "nav.quickRace", "Porsche race car on track", "shaun Bexley", "sbexley", "O9fJ3ju4iYE"),
        new("teams", "nav.teams", "Blurred pit crew preparing a race car", "BHARAT VISHAWAKARMA", "bharat05", "tpnjKFTPjek"),
        new("drivers", "nav.drivers", "Yellow racing helmet with black doodles and white designs", "Justin Reichelt", "justinreichelt", "3yaJMBtCK7k"),
        new("background", "credits.background", "Race cars speed down the track at night", "Thibault Lam Tran", "tlamtran_11", "XCK53qGxh0Y")
    ];
}
