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
        };
        public static string[] Keys(string script) => script.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
    }
}
