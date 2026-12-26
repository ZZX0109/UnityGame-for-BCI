using System;
using System.Collections.Generic;

namespace Neuralife.Rehab
{
    public static class Catalog
    {
        public static readonly Dictionary<string, Func<Lab>> All = new Dictionary<string, Func<Lab>>
        {
            ["M02"] = () => new Mirror(),
            ["M12"] = () => new Imagery(),
            ["M08"] = () => new SharedArm(),
            ["M07"] = () => new SpeechBoard(),
            ["M04"] = () => new Search(),
            ["M05"] = () => new Matching(),
            ["M01"] = () => new Pedals(),
            ["M03"] = () => new Reach(),
            ["M06"] = () => new Navigation(),
            ["M09"] = () => new Home(),
            ["M11"] = () => new TerminalHand(),
            ["M10"] = () => new Face(),
        };
        public static string[] Keys(string script) => script.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
    }
}
