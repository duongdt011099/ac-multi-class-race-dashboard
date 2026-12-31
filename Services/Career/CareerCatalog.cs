using MulticlassRace.Models;
using MulticlassRace.Services.Championships;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Career;

/// <summary>A real driver. The rating (0-99) sets their pace and their price.</summary>
public sealed record CareerDriver(string Name, string? Nationality, int Rating);

/// <summary>A real car model and the words that identify an installed car standing in for it, best match first.</summary>
public sealed record CareerModel(string Key, string Name, CareerClass Class, string[] Keywords);

/// <summary>A car of a series' entry list. Three drivers share it; the first one stands for the car.</summary>
public sealed record CareerEntry(CareerClass Class, string Number, string Team, string Model, string[] Drivers);

/// <summary>One race weekend. The days of practice and qualifying count back from the race; without the first there is no practice.</summary>
public sealed record CareerRound(
    string Name, string Circuit, string Country, int Month, int Day, int Minutes, CareerClass[] Classes,
    int? PracticeDaysBefore = 2, int QualifyingDaysBefore = 1);

public sealed record CareerSeries(string Key, string Name, string Color, IReadOnlyList<CareerRound> Rounds, IReadOnlyList<CareerEntry> Entries);

/// <summary>
/// The real world a career is played in, as published in December 2026.
///
/// Classes: WEC Hypercar = IMSA GTP, WEC LMGT3 = IMSA GTD and GTD Pro (all GT3 cars, raced here as one class).
/// The WEC has no LMP2 class except at Le Mans, so an LMP2 season pairs IMSA with the ELMS or the ALMS.
///
/// Entries: the 2027 WEC and IMSA lists where a seat was announced, otherwise the car's 2026 drivers; the 2026
/// ELMS and 2026-27 ALMS lists for LMP2. Sources: the 2026 and 2027 season pages of each series on Wikipedia,
/// rnt-motorsports.com and coffeecornermotorsport.com (2027 WEC entry list).
///
/// Ratings are this game's own estimate, not an official figure: drivers the FIA lists as Platinum start around
/// 84 and move with their 2026 championship results; everyone else is placed below them the same way.
/// </summary>
public static class CareerCatalog
{
    public const int FirstYear = 2027;

    public const string Wec = "wec";
    public const string Imsa = "imsa";
    public const string Elms = "elms";
    public const string Alms = "alms";

    /// <summary>Le Mans as a one-off for an LMP2 team: prize money and glory, no championship.</summary>
    public const string LeMans = "lemans";

    private const string LeMansCircuit = "Circuit de la Sarthe";

    private const CareerClass H = CareerClass.Hypercar;
    private const CareerClass P = CareerClass.Lmp2;
    private const CareerClass G = CareerClass.Gt3;

    public static IReadOnlyList<CareerModel> Models { get; } =
    [
        // Cars whose names differ from the real ones are the fictional-brand mods (RSS, URD, VRC) of the same car.
        new("ferrari-499p", "Ferrari 499P", H, ["499p", "ferrenzo_csp", "ferrenzo", "rss_mpl_furiano"]),
        new("toyota-tr010", "Toyota TR010 Hybrid", H, ["tr010", "gr010", "ts050", "ts040"]),
        new("porsche-963", "Porsche 963", H, ["963", "rss_mpl_protech"]),
        new("cadillac-v", "Cadillac V-Series.R", H, ["cadillac", "cadenza_csp", "cadenza", "dallas_vsr"]),
        new("bmw-m-hybrid", "BMW M Hybrid V8", H, ["bmw_m_hybrid", "bayro_m_hybrid", "bayro"]),
        new("aston-valkyrie", "Aston Martin Valkyrie", H, ["valkyrie", "rss_mpl_adonis"]),
        new("genesis-gmr001", "Genesis GMR-001", H, ["gmr_001", "gmr001", "gmr-001", "genesis"]),
        new("mclaren-mclhy", "McLaren MCL-HY", H, ["mcl_hy", "mcl-hy", "mclhy"]),
        new("ford-hypercar", "Ford Hypercar", H, ["gt41", "ford_lmdh", "ford_hypercar"]),

        new("oreca-07", "Oreca 07", P, ["oreca_07", "oreca07", "oreca", "loire07", "loire", "lmp2"]),

        new("ferrari-296", "Ferrari 296 GT3", G, ["296_gt3", "296gt3", "furiano_96", "ferrari_488_gt3", "488_gt3"]),
        new("porsche-992", "Porsche 911 GT3 R", G, ["992_gt3_r", "porsche_992_gt3", "protech_p92", "911_gt3_r"]),
        new("bmw-m4", "BMW M4 GT3", G, ["m4_gt3", "m4gt3", "bayer_i6", "bmw_z4_gt3"]),
        new("corvette-z06", "Chevrolet Corvette Z06 GT3.R", G, ["z06_gt3", "cortex_v8", "corvette_c7r"]),
        new("aston-vantage", "Aston Martin Vantage GT3", G, ["vantage_gt3", "gtm_adonis"]),
        new("mclaren-720s", "McLaren 720S GT3", G, ["720s_gt3", "macca_72", "650_gt3", "mp412c_gt3"]),
        new("mercedes-amg", "Mercedes-AMG GT3", G, ["mercer_v8", "mercedes_amg_gt3", "amg_gt3", "sls_gt3"]),
        new("ford-mustang", "Ford Mustang GT3", G, ["mustang_gt3", "hyperion_v8"]),
        new("lamborghini-gt3", "Lamborghini GT3", G, ["temerario_gt3", "lanzo_v10", "huracan_gt3"]),
        new("toyota-gt3", "Lexus / Toyota GR GT3", G, ["gr_gt3", "rc_f_gt3", "rcf_gt3", "gtr_gt3"])
    ];

    public static IReadOnlyList<CareerDriver> Drivers { get; } = ParseDrivers("""
        Max Verstappen,NLD,99
        Sébastien Buemi,CHE,95
        Brendon Hartley,NZL,95
        Kévin Estre,FRA,95
        Laurens Vanthoor,BEL,95
        Ryo Hirakawa,JPN,94
        Alessandro Pier Guidi,ITA,94
        Antonio Fuoco,ITA,94
        James Calado,GBR,94
        Kamui Kobayashi,JPN,94
        Nyck de Vries,NLD,93
        Dries Vanthoor,BEL,93
        Raffaele Marciello,CHE,93
        Antonio Giovinazzi,ITA,93
        Nicklas Nielsen,DNK,93
        Miguel Molina,ESP,92
        Jack Aitken,GBR,93
        Earl Bamber,NZL,93
        Alex Lynn,GBR,92
        Felipe Nasr,BRA,93
        Robin Frijns,NLD,92
        Sheldon van der Linde,ZAF,92
        René Rast,DEU,92
        Kevin Magnussen,DNK,92
        Robert Kubica,POL,92
        Mathieu Jaminet,FRA,91
        Will Stevens,GBR,91
        António Félix da Costa,PRT,91
        Mike Conway,GBR,91
        Norman Nato,FRA,90
        Yifei Ye,CHN,90
        Matt Campbell,AUS,91
        Julien Andlauer,FRA,91
        Laurin Heinrich,DEU,91
        Nick Yelloly,GBR,90
        Renger van der Zande,NLD,90
        Tom Blomqvist,GBR,90
        Louis Delétraz,CHE,91
        Ricky Taylor,USA,90
        Jordan Taylor,USA,89
        Filipe Albuquerque,PRT,89
        Sébastien Bourdais,FRA,89
        Marco Wittmann,DEU,90
        Philipp Eng,AUT,89
        Mikkel Jensen,DNK,90
        Malthe Jakobsen,DNK,90
        Harry Tincknell,GBR,89
        Marco Sørensen,DNK,90
        Ross Gunn,GBR,89
        Alex Riberas,ESP,86
        Tom Gamble,GBR,87
        Roman De Angelis,CAN,86
        Victor Martins,FRA,89
        Charles Milesi,FRA,89
        Ferdinand Habsburg,AUT,88
        Jules Gounon,AND,92
        Frédéric Makowiecki,FRA,88
        Stoffel Vandoorne,BEL,90
        Nick Cassidy,NZL,91
        Jean-Éric Vergne,FRA,90
        Loïc Duval,FRA,87
        Paul di Resta,GBR,87
        Théo Pourchaire,FRA,87
        Phil Hanson,GBR,88
        André Lotterer,DEU,88
        Pipo Derani,BRA,89
        Mathys Jaubert,FRA,84
        Paul-Loup Chatin,FRA,87
        Daniel Juncadella,ESP,90
        Grégoire Saucy,CHE,85
        Leonardo Fornaroli,ITA,86
        Logan Sargeant,USA,85
        Mike Rockenfeller,DEU,87
        Sebastian Priaulx,GBR,85
        Frederik Vesti,DNK,88
        Luke Browning,GBR,87
        Colin Braun,USA,87
        Tijmen van der Helm,NLD,82
        Bryce Aron,USA,77
        Pietro Fittipaldi,BRA,85
        Enzo Trulli,ITA,79
        Dan Harper,GBR,88
        Max Hesse,DEU,88
        Neil Verhagen,USA,87
        Connor De Phillippi,USA,88
        Kelvin van der Linde,ZAF,92
        Maro Engel,DEU,92
        Lucas Auer,AUT,91
        Luca Stolz,DEU,90
        Mirko Bortolotti,ITA,91
        Thomas Preining,AUT,92
        Ayhancan Güven,TUR,91
        Richard Lietz,AUT,88
        Klaus Bachler,AUT,88
        Alessio Rovera,ITA,91
        Davide Rigon,ITA,89
        Daniel Serra,BRA,89
        Tommaso Mosca,ITA,86
        Francesco Castellacci,ITA,79
        Simon Mann,USA,80
        François Hériau,FRA,71
        Thomas Flohr,CHE,64
        Mattia Drudi,ITA,90
        Nicki Thiim,DNK,90
        Jonny Adam,GBR,86
        Ian James,GBR,71
        Gray Newell,USA,70
        Zacharie Robichon,CAN,82
        Eduardo Barrichello,BRA,82
        Valentin Hasse-Clot,FRA,82
        Marvin Kirchhöfer,DEU,89
        Dennis Marschall,DEU,86
        Benjamin Goethe,DEU,84
        Tom Fleming,GBR,79
        Finn Gehrsitz,DEU,78
        Antares Au,HKG,66
        Alexander West,SWE,64
        Nicky Catsburg,NLD,89
        Tommy Milner,USA,86
        Antonio García,ESP,88
        Alexander Sims,GBR,88
        Charlie Eastwood,IRL,86
        Jonny Edgar,GBR,85
        Nico Varrone,ARG,86
        Ben Keating,USA,76
        Blake McDonald,USA,68
        James Cottingham,GBR,72
        Peter Dempsey,IRL,71
        Salih Yoluç,TUR,72
        Augusto Farfus,BRA,87
        Jens Klingmann,DEU,82
        Fran Rueda,ESP,78
        Sean Gelael,IDN,78
        Darren Leung,GBR,68
        Anthony McIntosh,USA,71
        Parker Thompson,CAN,80
        Maxime Martin,BEL,87
        Timur Boguslavskiy,RUS,81
        Lin Hodenius,NLD,78
        Matteo Cressoni,ITA,79
        Johannes Zelger,ITA,65
        Martin Berry,AUS,65
        Rui Andrade,AGO,76
        Abdulla Al-Khelaifi,QAT,66
        Ben Tuck,GBR,78
        Giammarco Levorato,ITA,79
        Stefano Gattuso,ITA,68
        Eric Powell,USA,69
        Tom Van Rompuy,BEL,72
        Hadrien David,FRA,81
        Esteban Masson,FRA,83
        José María López,ARG,89
        Clemens Schmid,AUT,82
        Petru Umbrărescu,ROU,67
        Riccardo Pera,ITA,81
        Yasser Shahin,AUS,72
        Ben Barnicoat,GBR,89
        Jack Hawksworth,GBR,88
        Kyle Kirkwood,USA,88
        Aaron Telitz,USA,81
        Benjamin Pedersen,DNK,78
        Andrea Caldarelli,ITA,88
        Sandy Mitchell,GBR,87
        Marcus Ericsson,SWE,87
        Hampus Ericsson,SWE,79
        Daniel Morad,CAN,84
        Jordan Pepper,ZAF,89
        Dennis Olsen,NOR,88
        Ben Barker,GBR,84
        Christopher Mies,DEU,88
        Frédéric Vervisch,BEL,86
        Max Esterson,USA,80
        Nikita Johnson,USA,80
        Harry King,GBR,86
        Nick Tandy,GBR,90
        Maximilian Götz,DEU,86
        Fabian Schiller,DEU,85
        Anthony Bartone,USA,67
        Matteo Cairoli,ITA,87
        Matt Bell,GBR,82
        Orey Fidani,CAN,68
        Felipe Fraga,BRA,86
        Sheena Monk,USA,70
        Albert Costa,ESP,88
        Danny Formal,CRI,81
        Trent Hindman,USA,81
        Alec Udell,USA,79
        Tom Dillmann,FRA,87
        Jeremy Clarke,USA,71
        Bijoy Garg,USA,74
        George Kurtz,USA,73
        Alex Quinn,GBR,85
        Toby Sowery,GBR,84
        Phil Fayer,CAN,68
        Ben Hanley,GBR,86
        Hunter McElrea,NZL,82
        Ian Aguilera,MEX,77
        Nick Boulle,USA,74
        Doriane Pin,FRA,80
        John Farano,CAN,68
        Griffin Peebles,AUS,80
        Tristan Vautier,FRA,86
        Tobias Lütke,CAN,69
        Mathias Beche,CHE,84
        Sami Meguetounif,FRA,80
        Steven Thomas,USA,70
        Scott Huffaker,USA,80
        David Heinemeier Hansson,DNK,76
        Ryan Dalziel,GBR,82
        Christian Rasmussen,DNK,84
        Dan Goldburg,USA,71
        Nolan Siegel,USA,82
        Jakub Śmiechowski,POL,79
        Misha Goikhberg,CAN,73
        Callum Ilott,GBR,88
        Theodor Jensen,DNK,80
        Rik Koen,NLD,77
        Conrad Laursen,DNK,79
        Naveen Rao,USA,69
        Josh Burdon,AUS,82
        Gerry Kraut,USA,63
        Dane Cameron,USA,88
        P. J. Hyett,USA,74
        Sebastián Álvarez,MEX,81
        Connor Zilisch,USA,87
        Jon Field,USA,65
        Lenny Ried,DEU,75
        Sérgio Sette Câmara,BRA,84
        Jean Glorieux,BEL,68
        Marlon Hernandez,FRA,76
        Lorenzo Fluxá,ESP,81
        Cem Bölükbaşı,TUR,80
        Jens Reno Møller,DNK,70
        Jonas Ried,DEU,79
        Ryan Cullen,IRL,77
        Vladislav Lomko,FRA,82
        John Falb,USA,69
        Manuel Espírito Santo,PRT,78
        Michael Jensen,DNK,66
        Jamie Chadwick,GBR,81
        Laurents Hörr,DEU,82
        Valerio Rinicella,ITA,78
        Jake Hughes,GBR,86
        Matthias Kaiser,LIE,80
        Paul Lafargue,FRA,79
        Job van Uitert,NLD,85
        Oliver Gray,GBR,81
        Louis Rousset,FRA,79
        Oliver Jarvis,GBR,87
        Marino Sato,JPN,82
        Daniel Schneider,BRA,70
        Jack Doohan,AUS,88
        Roy Nissany,ISR,81
        Edward Pearson,GBR,76
        James Allen,AUS,82
        Kriton Lendoudis,GRC,66
        Richard Verschoor,NLD,85
        Giorgio Roda,ITA,73
        Reshad de Gerus,FRA,82
        Adrien Closmenil,FRA,82
        Luca Ghiotto,ITA,86
        Georgios Kolovos,GRC,68
        François Perrodo,FRA,71
        Matthieu Vaxivière,FRA,87
        René Binder,AUT,82
        Horst Felbermayr Jr.,AUT,67
        Hugo Schwarze,DEU,75
        Jonathan Browne,IRL,76
        Jacek Zielonka,POL,69
        Charlie Wurz,AUT,80
        Sting Ray Robb,USA,79
        Max Garcia,USA,78
        August Raber,SWE,76
        Gianmarco Pradel,AUS,77
        Antti Rammo,EST,66
        Antoine Comeau,CAN,74
        Niels Koolen,NLD,70
        Louis Stern,FRA,76
        Torsten Kratz,DEU,69
        Cian Shields,GBR,78
        Alex Demirdjian,LBN,68
        """);

    private static readonly CareerEntry[] WecEntries = ParseEntries("""
        H|7|Toyota Racing|toyota-tr010|Kamui Kobayashi;Nyck de Vries;Mike Conway
        H|8|Toyota Racing|toyota-tr010|Sébastien Buemi;Brendon Hartley;Ryo Hirakawa
        H|007|Aston Martin THOR Team|aston-valkyrie|Harry Tincknell;Tom Gamble
        H|009|Aston Martin THOR Team|aston-valkyrie|Marco Sørensen;Alex Riberas
        H|12|Cadillac Hertz Team JOTA|cadillac-v|Will Stevens;Norman Nato;António Félix da Costa
        H|38|Cadillac Hertz Team JOTA|cadillac-v|Earl Bamber;Jack Aitken;Ricky Taylor
        H|15|BMW M Team WRT|bmw-m-hybrid|Raffaele Marciello;Kevin Magnussen;Dries Vanthoor
        H|20|BMW M Team WRT|bmw-m-hybrid|René Rast;Robin Frijns;Sheldon van der Linde
        H|17|Genesis Magma Racing|genesis-gmr001|André Lotterer;Pipo Derani;Mathys Jaubert
        H|19|Genesis Magma Racing|genesis-gmr001|Mathieu Jaminet;Paul-Loup Chatin;Daniel Juncadella
        H|50|Ferrari AF Corse|ferrari-499p|Nicklas Nielsen;Antonio Fuoco;Miguel Molina
        H|51|Ferrari AF Corse|ferrari-499p|Antonio Giovinazzi;Alessandro Pier Guidi;James Calado
        H|83|AF Corse|ferrari-499p|Phil Hanson;Robert Kubica;Yifei Ye
        H|59|McLaren United AS|mclaren-mclhy|Mikkel Jensen;Malthe Jakobsen;Grégoire Saucy
        H|95|McLaren United AS|mclaren-mclhy|Laurens Vanthoor;Alex Lynn;Leonardo Fornaroli
        H|66|Ford Racing|ford-hypercar|Logan Sargeant;Mike Rockenfeller
        H|67|Ford Racing|ford-hypercar|Sebastian Priaulx;Tom Blomqvist
        G|4|TF Sport DK Engineering|corvette-z06|Jonny Edgar;James Cottingham
        G|11|TF Sport|corvette-z06|Charlie Eastwood;Blake McDonald
        G|21|Vista AF Corse|ferrari-296|Alessio Rovera;Simon Mann;François Hériau
        G|54|Vista AF Corse|ferrari-296|Davide Rigon;Francesco Castellacci;Thomas Flohr
        G|23|Heart of Racing Team|aston-vantage|Jonny Adam;Gray Newell
        G|27|Heart of Racing Team|aston-vantage|Mattia Drudi;Zacharie Robichon;Ian James
        G|58|Garage 59|mclaren-720s|Tom Fleming;Benjamin Goethe;Finn Gehrsitz
        G|74|Garage 59|mclaren-720s|Dennis Marschall;Marvin Kirchhöfer;Antares Au
        G|62|Team Qatar by Iron Lynx|mercedes-amg|Maxime Martin;Timur Boguslavskiy;Abdulla Al-Khelaifi
        G|79|Iron Lynx|mercedes-amg|Lin Hodenius;Matteo Cressoni;Johannes Zelger
        G|69|Team WRT|bmw-m4|Max Hesse;Parker Thompson;Anthony McIntosh
        G|84|Team WRT|bmw-m4|Jens Klingmann;Fran Rueda;Augusto Farfus
        G|77|Proton Competition|ford-mustang|Ben Tuck;Eric Powell
        G|88|Proton Competition|ford-mustang|Giammarco Levorato;Stefano Gattuso
        G|78|Akkodis ASP Team|toyota-gt3|Hadrien David;Esteban Masson;Tom Van Rompuy
        G|87|Akkodis ASP Team|toyota-gt3|José María López;Clemens Schmid;Petru Umbrărescu
        G|91|Manthey|porsche-992|Klaus Bachler;Ayhancan Güven
        G|92|Manthey The Bend|porsche-992|Richard Lietz;Riccardo Pera;Yasser Shahin
        """);

    private static readonly CareerEntry[] ImsaEntries = ParseEntries("""
        H|5|JDC-Miller MotorSports|porsche-963|Sébastien Bourdais;Bryce Aron
        H|6|Porsche Penske Motorsport|porsche-963|Kévin Estre;Laurin Heinrich;Laurens Vanthoor
        H|7|Porsche Penske Motorsport|porsche-963|Felipe Nasr;Julien Andlauer
        H|10|Cadillac Wayne Taylor Racing|cadillac-v|Ricky Taylor;Filipe Albuquerque;Will Stevens
        H|40|Cadillac Wayne Taylor Racing|cadillac-v|Louis Delétraz;Jordan Taylor;Norman Nato
        H|23|Aston Martin THOR Team|aston-valkyrie|Ross Gunn;Roman De Angelis;Alex Riberas
        H|24|BMW M Team WRT|bmw-m-hybrid|Dries Vanthoor;Raffaele Marciello;Dan Harper
        H|25|BMW M Team WRT|bmw-m-hybrid|Sheldon van der Linde;Marco Wittmann;Robin Frijns
        H|31|Cadillac Whelen|cadillac-v|Jack Aitken;Earl Bamber;Frederik Vesti
        P|04|CrowdStrike Racing by APR|oreca-07|Alex Quinn;Toby Sowery;George Kurtz
        P|2|United Autosports USA|oreca-07|Mikkel Jensen;Ben Hanley;Phil Fayer
        P|22|United Autosports USA|oreca-07|Paul di Resta;Ian Aguilera;Nick Boulle
        P|8|Tower Motorsports|oreca-07|Tristan Vautier;Griffin Peebles;John Farano
        P|37|Intersport Racing|oreca-07|Sérgio Sette Câmara;Lenny Ried;Jon Field
        P|11|Shopify Rebellion by TDS|oreca-07|Mathias Beche;Sami Meguetounif;Tobias Lütke
        P|29|TDS Racing|oreca-07|Scott Huffaker;David Heinemeier Hansson;Steven Thomas
        P|18|Era Motorsport|oreca-07|Ryan Dalziel;Christian Rasmussen;Ben Keating
        P|43|Inter Europol Competition|oreca-07|Tom Dillmann;Bijoy Garg;Jeremy Clarke
        P|343|Inter Europol Competition|oreca-07|Jakub Śmiechowski;Nolan Siegel;Dan Goldburg
        P|52|Bryan Herta Autosport with PR1/Mathiasen|oreca-07|Callum Ilott;Theodor Jensen;Misha Goikhberg
        P|73|Unconventional Racing|oreca-07|Ferdinand Habsburg;Rik Koen;Naveen Rao
        P|79|JDC-Miller MotorSports|oreca-07|Josh Burdon;Gerry Kraut
        P|99|AO Racing|oreca-07|Dane Cameron;Sebastián Álvarez;P. J. Hyett
        G|03|Verstappen Racing|mercedes-amg|Jules Gounon;Daniel Juncadella;Max Verstappen
        G|033|Triarsi Competizione|ferrari-296|Daniel Serra;James Calado
        G|3|Corvette Racing by Pratt Miller|corvette-z06|Antonio García;Alexander Sims
        G|4|Corvette Racing by Pratt Miller|corvette-z06|Nicky Catsburg;Tommy Milner
        G|14|Gazoo Racing with Vasser Sullivan|toyota-gt3|Ben Barnicoat;Jack Hawksworth
        G|21|AF Corse USA|ferrari-296|Tommaso Mosca;Alec Udell
        G|46|Hanley Motorsports|bmw-m4|Connor De Phillippi;Neil Verhagen;Jordan Pepper
        G|63|TR3 Racing|lamborghini-gt3|Andrea Caldarelli;Marcus Ericsson;Daniel Morad
        G|64|Ford Racing|ford-mustang|Dennis Olsen;Ben Barker
        G|65|Ford Racing|ford-mustang|Christopher Mies;Frédéric Vervisch
        G|68|Car Blanche|aston-vantage|Nicki Thiim;Valentin Hasse-Clot
        G|69|GetSpeed Performance|mercedes-amg|Fabian Schiller;Maximilian Götz;Anthony Bartone
        G|75|75 Express|mercedes-amg|Maro Engel;Matteo Cairoli
        G|77|AO Racing|porsche-992|Nick Tandy;Harry King
        G|12|Vasser Sullivan Racing|toyota-gt3|Aaron Telitz;Benjamin Pedersen
        G|13|13 Autosport|corvette-z06|Matt Bell;Orey Fidani
        G|16|Myers Riley Motorsports|ford-mustang|Felipe Fraga;Sheena Monk
        G|27|Heart of Racing Team|aston-vantage|Eduardo Barrichello
        G|34|Conquest Racing|ferrari-296|Albert Costa
        G|45|Wayne Taylor Racing|lamborghini-gt3|Danny Formal;Trent Hindman
        G|59|RLL Team McLaren|mclaren-720s|Max Esterson;Nikita Johnson
        """);

    private static readonly CareerEntry[] ElmsLmp2 = ParseEntries("""
        P|3|DKR Engineering|oreca-07|Marlon Hernandez;Jean Glorieux
        P|7|Vector Sport|oreca-07|Lorenzo Fluxá;Cem Bölükbaşı;Jens Reno Møller
        P|10|Vector Sport|oreca-07|Pietro Fittipaldi;Vladislav Lomko;Ryan Cullen
        P|9|Proton Competition|oreca-07|Mike Rockenfeller;Jonas Ried
        P|14|TDS Racing|oreca-07|Sami Meguetounif;Scott Huffaker;Steven Thomas
        P|18|IDEC Sport|oreca-07|Laurents Hörr;Jamie Chadwick;Valerio Rinicella
        P|28|IDEC Sport|oreca-07|Paul-Loup Chatin;Job van Uitert;Paul Lafargue
        P|19|Rossa Racing by Virage|oreca-07|Manuel Espírito Santo;Rik Koen;John Falb
        P|20|Algarve Pro Racing|oreca-07|Malthe Jakobsen;Enzo Trulli;Michael Jensen
        P|25|Algarve Pro Racing|oreca-07|Jake Hughes;Tristan Vautier;Matthias Kaiser
        P|21|United Autosports|oreca-07|Oliver Jarvis;Marino Sato;Daniel Schneider
        P|22|United Autosports|oreca-07|Ben Hanley;Grégoire Saucy;Griffin Peebles
        P|24|Nielsen Racing|oreca-07|Jack Doohan;Roy Nissany;Edward Pearson
        P|27|Nielsen Racing|oreca-07|Alex Quinn;James Allen;Kriton Lendoudis
        P|29|Forestier Racing by Panis|oreca-07|Esteban Masson;Oliver Gray;Louis Rousset
        P|30|Duqueine Team|oreca-07|Richard Verschoor;Doriane Pin;Giorgio Roda
        P|34|Inter Europol Competition|oreca-07|Reshad de Gerus;Bijoy Garg
        P|43|Inter Europol Competition|oreca-07|Tom Dillmann;Nick Yelloly;Jakub Śmiechowski
        P|37|CLX Motorsport|oreca-07|Adrien Closmenil;Theodor Jensen;Ian Aguilera
        P|83|AF Corse|oreca-07|Matthieu Vaxivière;Antonio Fuoco;François Perrodo
        P|88|Proton Competition|oreca-07|René Binder;Horst Felbermayr Jr.
        P|99|AO by TF|oreca-07|Louis Delétraz;Dane Cameron;P. J. Hyett
        """);

    private static readonly CareerEntry[] AlmsLmp2 = ParseEntries("""
        P|2|United Autosports|oreca-07|Mikkel Jensen;Hunter McElrea;Phil Fayer
        P|22|United Autosports|oreca-07|Ian Aguilera;Sting Ray Robb;Giorgio Roda
        P|3|DKR Engineering|oreca-07|Laurents Hörr;Hugo Schwarze
        P|4|CrowdStrike Racing by APR|oreca-07|Louis Delétraz;Laurin Heinrich;George Kurtz
        P|11|Proton Competition|oreca-07|Charles Milesi;Victor Martins;Georgios Kolovos
        P|66|Proton Competition|oreca-07|Ferdinand Habsburg;Horst Felbermayr Jr.
        P|16|Team Virage|oreca-07|Jonathan Browne;Jacek Zielonka
        P|20|Algarve Pro Racing|oreca-07|Theodor Jensen;Charlie Wurz;Jens Reno Møller
        P|25|Algarve Pro Racing|oreca-07|Malthe Jakobsen;Enzo Trulli;Michael Jensen
        P|24|Nielsen Racing|oreca-07|Scott Huffaker;Max Garcia;Steven Thomas
        P|30|Duqueine Team|oreca-07|Gianmarco Pradel;August Raber;Antti Rammo
        P|34|Inter Europol Competition|oreca-07|Bijoy Garg;Antoine Comeau;Niels Koolen
        P|43|Inter Europol Competition|oreca-07|Nick Yelloly;Cian Shields;Torsten Kratz
        P|37|CLX Motorsport|oreca-07|Matthieu Vaxivière;Adrien Closmenil;Louis Stern
        P|55|AF Corse|oreca-07|Phil Hanson;Jack Doohan;Alex Demirdjian
        P|83|AF Corse|oreca-07|Julien Andlauer;Nico Varrone;Jeremy Clarke
        """);

    private static CareerEntry[] WecGt3 => WecEntries.Where(e => e.Class == G).ToArray();

    /// <summary>
    /// Three drivers for every car of a series. An entry with fewer, or with one who is in another car of the series, is
    /// completed with the closest driver by rating who races this class in one of the other series.
    /// </summary>
    private static CareerEntry[] WithCrews(CareerEntry[] entries)
    {
        var ratings = Drivers.ToDictionary(d => d.Name, d => d.Rating);
        var seated = entries.SelectMany(e => e.Drivers).ToHashSet();
        var used = new HashSet<string>();
        var others = new[] { WecEntries, ImsaEntries, ElmsLmp2, AlmsLmp2 }
            .SelectMany(e => e)
            .SelectMany(e => e.Drivers.Select(d => (Name: d, e.Class)))
            .Where(d => !seated.Contains(d.Name))
            .Distinct()
            .ToList();

        return entries.Select(entry =>
        {
            var crew = entry.Drivers.Where(used.Add).ToList();

            while (crew.Count < CareerRules.CrewSize)
            {
                var level = crew.Count > 0 ? crew.Min(d => ratings[d]) : CareerRules.SilverFrom;
                var next = others.Where(d => !used.Contains(d.Name))
                    .OrderByDescending(d => d.Class == entry.Class)
                    .ThenBy(d => Math.Abs(ratings[d.Name] - level))
                    .ThenBy(d => d.Name, StringComparer.Ordinal)
                    .First().Name;
                used.Add(next);
                crew.Add(next);
            }

            return entry with { Drivers = [.. crew] };
        }).ToArray();
    }

    /// <summary>
    /// The classes of each IMSA round (rounds not listed run all of them). GTD and GTD Pro are one class here,
    /// so a round with either of them has GT3 cars.
    /// </summary>
    private static readonly Dictionary<string, CareerClass[]> ImsaClasses = new()
    {
        ["Grand Prix of Long Beach"] = [H, G],
        ["Monterey SportsCar Championship"] = [H, G],
        ["Detroit Sports Car Classic"] = [H, G],
        ["Chevrolet Grand Prix"] = [P, G],
        ["GT Challenge at VIR"] = [G]
    };

    public static IReadOnlyList<CareerSeries> Series { get; } =
    [
        new(Wec, "WEC", "#2f7de1", FromPreset(Wec, r => r.Circuit == LeMansCircuit ? [H, P, G] : [H, G]),
            WithCrews([.. WecEntries, .. ElmsLmp2])),
        new(Imsa, "IMSA", "#e8a317",
            // Really on 11 July, the day the WEC races in São Paulo. A GT3 team is in both, so here it is a week later.
            FromPreset(Imsa, r => ImsaClasses.GetValueOrDefault(r.Name, [H, P, G]))
                .Select(r => r.Name == "Chevrolet Grand Prix" ? r with { Day = 18 } : r).ToList(),
            WithCrews(ImsaEntries)),

        // The real LMGT3 and GT3 fields of these two series are not listed here: the WEC's GT3 cars stand in as traffic.
        new(Elms, "ELMS", "#23a6a0", FromPreset(Elms, _ => [P, G]), WithCrews([.. ElmsLmp2, .. WecGt3])),
        new(Alms, "ALMS", "#c2571a",
            [
                // The 2026-27 season (held in Europe, November to February) laid out over one calendar year.
                // Two races share a weekend: one practice, and both grids are decided before the first race.
                new("4 Hours of Jerez, Race 1", "Jerez", "Spain", 1, 16, 240, [P, G]),
                new("4 Hours of Jerez, Race 2", "Jerez", "Spain", 1, 17, 240, [P, G], null, 2),
                new("4 Hours of Portimão, Race 1", "Algarve International Circuit", "Portugal", 2, 20, 240, [P, G]),
                new("4 Hours of Portimão, Race 2", "Algarve International Circuit", "Portugal", 2, 21, 240, [P, G], null, 2),
                new("4 Hours of Le Castellet, Race 1", "Paul Ricard", "France", 11, 13, 240, [P, G]),
                new("4 Hours of Le Castellet, Race 2", "Paul Ricard", "France", 11, 14, 240, [P, G], null, 2)
            ],
            WithCrews([.. AlmsLmp2, .. WecGt3])),
        new(LeMans, "Le Mans", "#c9a227", FromPreset(Wec, _ => [H, P, G]).Where(r => r.Circuit == LeMansCircuit).ToList(),
            WithCrews([.. WecEntries, .. ElmsLmp2]))
    ];

    /// <summary>Installed track names to look for per real circuit, best match first.</summary>
    public static IReadOnlyDictionary<string, string[]> Circuits { get; } = new Dictionary<string, string[]>
    {
        ["Lusail International Circuit"] = ["lusail", "losail", "qatar"],
        ["Imola"] = ["rj_imola", "fn_imola", "imola"],
        ["Silverstone"] = ["ks_silverstone", "silverstone"],
        ["Spa-Francorchamps"] = ["fn_spa", "spa_24hr", "spa", "francorchamps"],
        [LeMansCircuit] = ["fn_lemans", "lemans", "le_mans", "sarthe"],
        ["Interlagos"] = ["interlagos", "jose_carlos_pace"],
        ["Circuit of the Americas"] = ["cota", "circuit_of_the_americas", "acu_cota", "americas", "acu_unitedstates"],
        ["Fuji Speedway"] = ["fuji"],
        ["Bahrain International Circuit"] = ["bahrain", "sakhir"],
        ["Daytona International Speedway"] = ["daytona"],
        ["Sebring International Raceway"] = ["sebring"],
        ["Long Beach Street Circuit"] = ["long beach", "long_beach", "longbeach"],
        ["Laguna Seca"] = ["laguna"],
        ["Detroit Street Circuit"] = ["detroit"],
        ["Watkins Glen International"] = ["watkins", "glen"],
        ["Canadian Tire Motorsport Park (Mosport)"] = ["mosport", "canadian_tire"],
        ["Road America"] = ["road_america", "roadamerica"],
        ["Virginia International Raceway"] = ["virginia", "vir_"],
        ["Indianapolis Motor Speedway"] = ["indianapolis"],
        ["Road Atlanta"] = ["road_atlanta", "roadatlanta"],
        ["Barcelona-Catalunya"] = ["fn_barcelona", "ks_barcelona", "barcelona", "catalunya"],
        ["Paul Ricard"] = ["paul_ricard", "ricard"],
        ["Algarve International Circuit"] = ["portimao", "algarve"],
        ["Jerez"] = ["jerez"]
    };

    /// <summary>
    /// Roughly how long a Hypercar needs for a qualifying lap, in seconds, so that simulated times look right. Estimates;
    /// only the differences between the cars decide anything.
    /// </summary>
    private static readonly Dictionary<string, double> LapSeconds = new()
    {
        ["Lusail International Circuit"] = 98,
        ["Imola"] = 90,
        ["Silverstone"] = 102,
        ["Spa-Francorchamps"] = 120,
        [LeMansCircuit] = 203,
        ["Interlagos"] = 83,
        ["Circuit of the Americas"] = 110,
        ["Fuji Speedway"] = 89,
        ["Bahrain International Circuit"] = 107,
        ["Daytona International Speedway"] = 93,
        ["Sebring International Raceway"] = 107,
        ["Long Beach Street Circuit"] = 72,
        ["Laguna Seca"] = 73,
        ["Detroit Street Circuit"] = 66,
        ["Watkins Glen International"] = 92,
        ["Canadian Tire Motorsport Park (Mosport)"] = 65,
        ["Road America"] = 108,
        ["Virginia International Raceway"] = 94,
        ["Indianapolis Motor Speedway"] = 74,
        ["Road Atlanta"] = 70,
        ["Barcelona-Catalunya"] = 91,
        ["Paul Ricard"] = 100,
        ["Algarve International Circuit"] = 90,
        ["Jerez"] = 85
    };

    /// <summary>A strong qualifying lap of a class on a circuit, in seconds.</summary>
    public static double QualifyingLap(string circuit, CareerClass cls)
        => LapSeconds.GetValueOrDefault(circuit, 100) * cls switch { CareerClass.Hypercar => 1, CareerClass.Lmp2 => 1.05, _ => 1.14 };

    public static CareerSeries FindSeries(string key) => Series.First(s => s.Key == key);

    private static readonly Dictionary<string, CareerDriver> DriversByName =
        Drivers.ToDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase);

    public static CareerDriver? FindDriver(string name) => DriversByName.GetValueOrDefault(name);

    private static readonly HashSet<string> RealTeams = new[] { WecEntries, ImsaEntries, ElmsLmp2, AlmsLmp2 }
        .SelectMany(entries => entries)
        .Select(e => e.Team)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsRealTeam(string name) => RealTeams.Contains(name);

    public static CareerModel? FindModel(string? key) => Models.FirstOrDefault(m => m.Key == key);

    /// <summary>The name a class goes by in a series, e.g. a Hypercar is a GTP in IMSA.</summary>
    public static string ClassName(CareerClass cls, string? series = null) => (cls, series) switch
    {
        (CareerClass.Hypercar, Imsa) => "GTP",
        (CareerClass.Hypercar, _) => "Hypercar",
        (CareerClass.Lmp2, _) => "LMP2",
        (_, Imsa) => "GTD",
        (_, null) => "GT3",
        _ => "LMGT3"
    };

    public static string ClassColor(CareerClass cls) => cls switch
    {
        CareerClass.Hypercar => "#e10600",
        CareerClass.Lmp2 => "#0057b8",
        _ => "#3fa34d"
    };

    private static List<CareerRound> FromPreset(string key, Func<PresetRound, CareerClass[]> classes)
        => ChampionshipPresets.Find(key)!.Rounds
            .Select(r => new CareerRound(r.Name, r.Circuit, r.Country, r.Date.Month, r.Date.Day, r.Minutes, classes(r), r.PracticeDaysBefore, r.QualifyingDaysBefore))
            .ToList();

    private static IEnumerable<string[]> Rows(string text, char separator)
        => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(separator, StringSplitOptions.TrimEntries));

    private static CareerDriver[] ParseDrivers(string text)
        => Rows(text, ',')
            .Select(c => new CareerDriver(c[0], Countries.GetNameByCode(c[1]), int.Parse(c[2])))
            .ToArray();

    private static CareerEntry[] ParseEntries(string text)
        => Rows(text, '|')
            .Select(c => new CareerEntry(c[0] switch { "H" => H, "P" => P, _ => G }, c[1], c[2], c[3], c[4].Split(';')))
            .ToArray();
}
