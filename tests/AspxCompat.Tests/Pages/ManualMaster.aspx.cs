using System;
using System.Web.UI;

namespace Fixtures
{
    public partial class ManualMaster : Page
    {
        protected void Page_PreRender(object sender, EventArgs e)
        {
            var trace = ((InteractiveMaster)Master).Trace;
            Result.Text = trace == "" ? "No master lifecycle events" : trace;
        }
    }
}
