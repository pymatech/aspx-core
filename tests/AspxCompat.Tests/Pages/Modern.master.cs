using System;
using System.Web;
using System.Web.UI;

namespace Fixtures
{
    public partial class ModernMaster : MasterPage
    {
        protected string Markup { get { return "<meta name=\"raw\" />"; } }

        protected void Page_Load(object sender, EventArgs e)
        {
            var count = (int)(HttpContext.Current.Session["count"] ?? 0) + 1;
            HttpContext.Current.Session["COUNT"] = count;
            Visit.Text = Session["Owner"] + " visit " + count;
            if (Request == "abandon") Session.Abandon();
        }

        private string Request { get { return (string)Session["command"]; } }
    }
}
