using System;
using System.Web.UI;

namespace Fixtures
{
    public partial class MarkupOnlyMaster : Page
    {
        protected void Page_Load(object sender, EventArgs e)
        {
            Result.Text = Master != null && Master.Page == this ? "Master linked" : "Master missing";
        }
    }
}
