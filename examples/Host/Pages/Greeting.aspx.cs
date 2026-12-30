using System;
using System.Web.UI;

public partial class Greeting : Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        if (!IsPostBack)
            Message.Text = "Enter your name.";
    }

    protected void Submit_Click(object sender, EventArgs e)
    {
        Message.Text = "Hello, " + Server.HtmlEncode(Name.Text);
    }
}
