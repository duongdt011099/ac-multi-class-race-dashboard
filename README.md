<p align="center">
  <a href="https://duongdt011099.github.io/ac-multi-class-race-dashboard/">
    <img src="docs/images/readme/banner.webp" alt="Multi-Class Race: the complete multi-class endurance mod for Assetto Corsa" width="900">
  </a>
</p>

<p align="center">
  <a href="https://github.com/duongdt011099/ac-multi-class-race-dashboard/releases/latest"><img src="https://img.shields.io/github/v/release/duongdt011099/ac-multi-class-race-dashboard?style=for-the-badge&color=e10600&label=release" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011-1fd18b?style=for-the-badge&logo=windows&logoColor=white" alt="Windows 10 / 11">
  <img src="https://img.shields.io/badge/.NET-10-512bd4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 10">
  <img src="https://img.shields.io/badge/languages-10-ffc83d?style=for-the-badge" alt="10 languages">
</p>

<p align="center">
  <a href="https://github.com/duongdt011099/ac-multi-class-race-dashboard/releases/latest"><b>Download</b></a> ·
  <a href="https://duongdt011099.github.io/ac-multi-class-race-dashboard/"><b>Website</b></a> ·
  <a href="#running-a-race--step-by-step"><b>Quick start</b></a> ·
  <a href="https://github.com/duongdt011099/ac-multi-class-race"><b>Lua app</b></a> ·
  <a href="https://github.com/duongdt011099/ac-multi-class-race-dashboard/issues"><b>Report an issue</b></a>
</p>

---

**Multi-Class Race** is the complete multi-class mod for Assetto Corsa and Content Manager. Run your own **Hypercar, LMP2 and GT3 championship** with two parts that install together:

- **Endurance Race Dashboard**, the desktop app: plan the season, manage teams and drivers, and start every session.
- **Multi_Class**, the in-game app: rolling starts, a safety car, full course yellows and a class leaderboard.

Results, points and trophies come back on their own.

<p align="center">
  <img src="docs/images/app/en/races.webp" alt="The Races page: a season calendar with track photos, track maps, race lengths and each round's status" width="100%">
</p>

## ✨ Highlights

<table>
  <tr>
    <td width="50%" valign="top">
      <img src="docs/images/app/en/race-results.webp" alt="Race results for the 24 Hours of Le Mans, GT3 class">
      <h3>🏁 Results that import themselves</h3>
      The in-game app saves every practice, qualifying and race result. The dashboard picks them up, applies your point system and moves the round to <i>finished</i>.
    </td>
    <td width="50%" valign="top">
      <img src="docs/images/app/en/standings.webp" alt="Season standings with a podium for the top three GT3 drivers">
      <h3>🏆 Standings per class</h3>
      Every class has its own table and podium, with points from the scoring rules you define.
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <img src="docs/images/app/en/qualifying.webp" alt="Session window with qualifying times and the Start Session button">
      <h3>🚦 Start sessions from the dashboard</h3>
      Pick weather and time of day, then start practice, qualifying or the race. The grid is ordered by class and qualifying position.
    </td>
    <td width="50%" valign="top">
      <img src="docs/images/app/en/quick-race-grid.webp" alt="Quick Race grid builder with Hypercar and GT3 columns">
      <h3>⚡ Quick Race</h3>
      A one-off race with no championship: build a grid of custom classes, drag cars into the start order and go.
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <img src="docs/images/app/en/drivers.webp" alt="Drivers page with car numbers, liveries, teams, classes and AI settings">
      <h3>👥 Teams and drivers</h3>
      Car, skin, nationality, AI strength and aggression for every driver, with livery previews from your own game install.
    </td>
    <td width="50%" valign="top">
      <img src="docs/images/app/en/achievements.webp" alt="Achievements page with a diamond World Champion trophy and race cups">
      <h3>💎 A trophy cabinet</h3>
      Gold cups for race wins, silver and bronze for season podiums, and a diamond cup when you become World Champion.
    </td>
  </tr>
</table>

## 🎮 Race control, inside the sim

The **Multi_Class** Lua app (Custom Shaders Patch) installs with the dashboard and switches on when you start a session from it.

| | |
| --- | --- |
| **Rolling start** | The cars are placed on track at the double-file point and leave one by one, then form up in double file by class. A banner shows which class is leaving and how many cars go before you, and your car stays locked until your turn. The music ends at the green and five green lights mark the start. Turn on **Enable formation lap** in the app's settings (off by default) to drive a full lap behind the safety car first, with an optional autopilot for your car. |
| **Safety car** | With the formation lap on, a real car leads the field during that lap and keeps the AI from passing it. |
| **Full course yellow** | A stopped or crashed car brings out a yellow. Every car slows to the yellow speed until the track is clear, then a countdown restarts the race. |
| **Blue flag lights** | The track's own marshal panels show blue only near a car about to be lapped. They work in replays too. |
| **Chequered flag lights** | The marshal panels near the finish line blink a chequered flag while a car on its last lap approaches. Switched on and off together with the blue flag lights. |
| **Class leaderboard** | Overall and class positions with gaps, plus a compact view of your own class with fuel levels. Or pick the bottom bar: your class in one row at the bottom of the screen. A coloured line above each car shows its fuel. |
| **Live track map** | The track outline with one dot per car in its class color, showing class or overall position. |
| **Visible car limit** | Draws only the cars nearest to you (10 by default, most of them ahead) for more performance on slower PCs. Hidden cars keep racing as normal. |
| **Smarter multi-class AI** | Faster classes go around slower cars instead of queueing behind them, and cars that get stuck are freed. |
| **Crash guard** | An AI car sent to the pits after a crash stays there for 240 seconds while it is repaired, then rejoins for one more chance. A second crash ends its race. |
| **Pit stop jacks** | A car that stops in its pit box is slowly lifted on air jacks, and stays up while it is serviced. Your car is then slowly turned about 47° towards the pit lane while still in the air, and you can drive as soon as it is dropped back on its wheels. |
| **Timed races** | From 5 minutes to 24 hours. Assetto Corsa only knows lap races, so the app runs the clock and ends the race on the leader's final lap. |

> [!IMPORTANT]
> **The rolling start is always on**, with or without the formation lap. During the formation lap the human driver can accelerate freely with no speed limit, but you must respect the AI drivers in their single or double file formation.

## 🧰 Everything you can do

- **Manage your series**: create championships, add seasons, create races, and watch each race move through its status: not started, in progress (after practice/qualifying results are loaded), and finished (after the race is done). You can clone a season to reuse its full race calendar for a new one.
- **Start from a real calendar**: create a championship from the 2027 WEC, IMSA or ELMS season. The season, its races and their real lengths are created for you; you then choose an installed track for each race.
- **Define your classes**: build class settings on the **Class Settings** page: a named set of classes (for example Hypercar, LMP2, GT3), each with its own color, reorderable, with one set marked as the default.
- **Manage teams and drivers**: assign each team its classes (one class per class setting), set each driver's car and skin, AI strength and aggression (a fixed value, or a range like Content Manager's: each session rolls every car a value inside it) and nationality. Your own name, team and car are chosen in each season, on the Races tab. Drivers take their classes from their team.
- **Set up and run race sessions**: choose which teams race in which event, then run Practice, Qualifying and Race sessions.
- **Career**: start a GT3 team and race the real WEC and IMSA calendars in the same season, then earn your way up to LMP2 (IMSA, Le Mans and ELMS or ALMS) and Hypercar. Sign real drivers and sponsors, earn money every week, and replace worn engines and parts before they break.
- **Quick Race**: run a one-off race without a championship, class setting or points. Pick the track and race length, build a grid of custom classes (or reuse a class setting), add drivers from your teams or as custom drivers with random American names, drag cars and class columns into the start order, then start the session. Finished quick races are kept in a history with your finishing position.
- **Race by laps or by the clock**: set a race to a lap count (1–120) or a timed race from 5 minutes up to 24 hours.
- **Import results automatically**: practice, qualifying and race results are loaded for you, and the dashboard handles standings and points.
- **Create ready-to-load grids**: generate grid and race preset files you can open directly in Content Manager, ordered by class and qualifying position.
- **See the cars**: preview each car's livery right from your game installation.
- **Score the championship your way**: set up your own point systems (who earns points for finishing where) and apply them per race.
- **Run full seasons with a fixed number of rounds**: each season has a set number of rounds (8 by default). When every round is finished the season ends and becomes read-only: its races can no longer be added, edited or deleted, and the season cannot be deleted. Seasons created before rounds existed show **Rounds not set**; set the rounds on the **Championship** page before adding races to them.
- **Become World Champion**: when the last round of a season finishes and you are first in your class, a celebration popup shows the diamond cup and the class podium. Otherwise a toast tells you where you finished.
- **Collect trophies**: the **Achievements** page is your trophy cabinet. You earn a gold cup for every race you win, silver and bronze cups for finishing second or third in a season, and a large diamond cup for a world title, each with the race or season engraved on it. Click a cup to see it on a podium with confetti.
- **Use it in your language**: the dashboard comes in 10 languages, Arabic right-to-left included.
- **Stay up to date**: the main menu shows the app version and lets you check for a newer release. Turn on **Allow pre-release versions** in the settings menu to also get release candidates (such as `v1.0.0-rc1`); it is off by default.

## 📦 Installing the app

**You need:** Windows 10 or 11, Assetto Corsa, Content Manager, and the Microsoft Edge WebView2 Runtime (current versions of Windows already include it).

1. Open the [**latest release**](https://github.com/duongdt011099/ac-multi-class-race-dashboard/releases/latest).
2. Download the installer (`EnduranceRaceDashboardSetup.exe`).
3. Run the installer. If Windows shows a security prompt, choose **More info → Run anyway**.
4. Follow the on-screen steps. When the wizard asks for the **game path**, choose your Assetto Corsa root folder.
5. When finished, open **Endurance Race Dashboard** from the Start menu or desktop shortcut. It opens in its own window; closing the window keeps it running in the tray, and **Exit** in the tray menu stops it. It cannot be opened from a web browser.
6. To update later, download the newest installer and run it again; your data is kept.

## 🏎️ Running a race — step by step

1. **Create your championship.** From the **Championship** page, press **New Championship** and pick a WEC, IMSA or ELMS preset, or create it manually and add a season to it. It takes a copy of your teams and drivers as they are at that moment; later changes in the main menu do not touch it. When you need another season with the same races, use the clone action on the season to copy it.
2. **Set up your classes.** On the **Class Settings** page, create a class setting: add each class with a name and color, reorder them, and mark one class setting as the default. Teams pick their classes from these settings.
3. **Create the races.** Open the season and add each race event (name, country, race length — laps or timed — and a point system; create one on the **Point Settings** page first if you haven't).
4. **Add teams and drivers.** Use the **Teams** and **Drivers** pages. Assign each team its classes, and create drivers one by one or add a whole batch from a preset file. A championship that already exists only gets teams you add later with **Get new teams** on the race's **Teams** tab.
5. **Set up the event.** Open the race and use the **Teams** tab to choose which teams are taking part.
6. **Practice and Qualifying.** After the session, its result is imported automatically (or with **Import Result** if you need to load a file by hand) and the race status moves to **in progress**. You can then export the qualifying grid and the race preset, ready to open in Content Manager.
7. **The race.** After the race finishes, its result is imported automatically from the race results folder. The dashboard builds the standings, applies the points, and marks the race as **finished**.
8. **Finish the season.** Each season has a fixed number of rounds, set when you add it and editable on the **Championship** page until it ends. You cannot add more races than that. When the last round is finished the season closes and goes read-only, trophies are awarded, and if you are first in your class you are crowned World Champion. Seasons from older versions show **Rounds not set**: enter the number of rounds there before adding races.
9. **Admire your trophies.** Open **Achievements** from the main menu to see your cups. Winning a race adds a gold cup; the season result adds a silver, bronze or diamond cup.

> [!NOTE]
> The in-game Lua app (multi-class leaderboard, safety car, rolling start and the rest) is only active when you start the session from the dashboard.

## 💡 Tips

- A finished season is read-only. To reuse its calendar, clone it; the clone starts fresh with the same number of rounds.
- Round status updates as you go: no data means "not started", practice/qualifying loaded means "in progress", race loaded means "finished".
- A team can have one class per class setting. If you add a new class setting, go back to the **Teams** page and assign each team's class for it.
- One class setting is always the default and cannot be unset; to change it, open another class setting and mark it as the default instead.
- If two drivers use the same car and skin combo, load their results once with the right driver selected so they are not mixed up.
- If a result needs correcting, import the file again in place of the old one.
- Results come from the [Multi Class Race Leaderboard](https://github.com/duongdt011099/ac-multi-class-race) output and are saved to `Documents/Assetto Corsa/mcr-results` automatically.

## 🛠️ For contributors

The app is a Blazor Server (.NET 10) project with a SQLite database, hosted in a WebView2 window. Build and test it with:

```powershell
dotnet build multi-class-race-dashboard.csproj
dotnet test tests/MulticlassRace.Tests
```

<details>
<summary><b>Project layout</b></summary>

| Folder | What lives there |
| --- | --- |
| `Components/Pages` | One page per route. Each page is a thin `.razor` file (markup) plus a `.razor.cs` code-behind. |
| `Components/Features/<Feature>` | Dialogs and panels that belong to one feature (Teams, Drivers, Races, Achievements). |
| `Components/Shared` | Reusable pieces: `Modal`, `ConfirmDialog`, `FormField`, `AppSelect`, `DataTable`, `SortableHeader`, `Pagination`, `StatusBadge`, `PageBase`, ... Use these instead of writing new markup for dialogs, tables, or dropdowns. |
| `ViewModels` | What the UI binds to, plus plain classes holding UI rules (list queries, form validation, session rules) that can be unit tested without rendering anything. |
| `Common` | Small generic helpers such as `PagedList<T>` and `SortState<T>`. |
| `Mapping` | Entity to view-model mapping, as extension methods, one file per aggregate. |
| `Services/<Feature>` | Business logic grouped by feature (Championships, Races, Teams, Drivers, Settings, Results, AssettoCorsa, Updates, Notifications). An interface sits next to its implementation, and each feature registers itself in its own `*ServiceRegistration.cs`. |
| `BackgroundServices` | Hosted workers (update check, Lua result import and cleanup). |
| `Infrastructure` | Process-level plumbing: single-instance guard, tray icon, paths, logging, startup failure reporting. |
| `Web` | Middleware and HTTP endpoints (uploads, game images, game folder gate). |
| `Repositories` | EF Core data access. |
| `Data` | `AppDbContext`, one `IEntityTypeConfiguration` per entity in `Configurations`, JSON `Converters`, and `Seed` data. |
| `assetto-corsa-app/Multi_Class` | The in-game Lua app. `Multi_Class.lua` is the entry point; all logic lives in `src/`. |
| `docs` | The project website (GitHub Pages). |
| `tests/MulticlassRace.Tests` | xUnit and bUnit tests. They use an in-memory SQLite database and never touch `app.db`. |

</details>

## 📄 License

This project is licensed under the **MIT License** with additional terms. See the [`LICENSE`](LICENSE) file for the full text.

- You may **read, study, and contribute** to the source code.
- The **author credit** ("Duong Do") must not be removed or changed in any copy or derivative work.
- Redistributing or publishing the **complete source code** as a standalone repository or release is **not permitted**.

<sub>Photos in the app are from Unsplash; the photographers are named under <b>Credits</b> in the main menu. Banner and website photos from Unsplash by <a href="https://unsplash.com/photos/XCK53qGxh0Y">Thibault Lam Tran</a>, <a href="https://unsplash.com/photos/oporpwHfkK4">Hans</a>, <a href="https://unsplash.com/photos/PE_NusAR3pU">Sooi Meeus</a> and <a href="https://unsplash.com/photos/6l6XOeYS6BY">Benoit Fraikin</a>.</sub>
