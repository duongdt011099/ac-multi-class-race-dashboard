using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using MulticlassRace.Infrastructure;

namespace MulticlassRace.Tests.Infrastructure;

public class SplashScreenTests
{
    [Fact]
    public void Splash_UsesTheDashboardIcon()
    {
        var type = typeof(SplashScreen).GetNestedType("SplashForm", BindingFlags.NonPublic)!;
        byte[]? shown = null;
        var thread = new Thread(() =>
        {
            using var form = (Form)Activator.CreateInstance(type)!;
            shown = Pixels(form.Icon!);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        using var expected = DashboardIcon.Load();
        Assert.Equal(Pixels(expected!), shown);
    }

    private static byte[] Pixels(Icon icon)
    {
        using var stream = new MemoryStream();
        icon.Save(stream);
        return stream.ToArray();
    }
}
