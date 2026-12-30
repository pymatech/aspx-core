using System;
using System.Web.UI;

namespace Fixtures
{
    public partial class MasterLifecycle : Page
    {
        protected void Page_Init(object sender, EventArgs e) { ((InteractiveMaster)Master).Trace += "PI "; }
        protected void Page_Load(object sender, EventArgs e) { ((InteractiveMaster)Master).Trace += "PL "; }
        protected void Page_PreRender(object sender, EventArgs e) { ((InteractiveMaster)Master).Trace += "PP "; }
    }
}
