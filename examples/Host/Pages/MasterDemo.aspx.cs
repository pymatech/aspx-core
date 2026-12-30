using System;
using System.Web.UI;

namespace Samples
{
    public partial class MasterDemo : Page
    {
        protected void Page_Load(object sender, EventArgs e)
        {
            if (!IsPostBack)
                Message.Text = "Enter a name.";
        }

        protected void Submit_Click(object sender, EventArgs e)
        {
            Message.Text = "Hello, " + Server.HtmlEncode(Name.Text);
        }
    }
}
