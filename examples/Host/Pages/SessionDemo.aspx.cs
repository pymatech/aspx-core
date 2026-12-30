using System;
using System.Web.UI;

namespace Samples
{
    public partial class SessionDemo : Page
    {
        protected int Visits { get; private set; }

        protected void Page_Load(object sender, EventArgs e)
        {
            Visits = (int)(Session["Visits"] ?? 0) + 1;
            Session["Visits"] = Visits;
        }
    }
}
