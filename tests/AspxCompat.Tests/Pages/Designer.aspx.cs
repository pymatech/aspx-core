using System;
using System.Web.UI;
using FixtureSupport;

namespace Fixtures
{
    public partial class DesignerPage : Page
    {
        protected void Page_Load(object sender, EventArgs e)
        {
            if (!IsPostBack)
                Output.Text = Message.Format("ready");
        }

        protected void Submit_Click(object sender, EventArgs e)
        {
            Output.Text = Message.Format(Server.HtmlEncode(Input.Text));
        }
    }
}
