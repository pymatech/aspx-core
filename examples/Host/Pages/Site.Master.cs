using System;
using System.Web.UI;

namespace Samples
{
    public partial class SiteMaster : MasterPage
    {
        protected void Page_Load(object sender, EventArgs e)
        {
            RequestStatus.Text = Page.IsPostBack ? "Master: postback" : "Master: first request";
        }
    }
}
