using System.Web.UI;

namespace Fixtures
{
    public partial class Modern : Page
    {
    }
}

namespace Fixtures.Helpers
{
    public static class Scoped
    {
        public static string Helper() { return "imported namespace"; }
    }
}
