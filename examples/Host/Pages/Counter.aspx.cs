using System;
using System.Web.UI;

public partial class Counter : Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        if (!IsPostBack)
            Count.Text = "0";
    }

    protected void Increment_Click(object sender, EventArgs e)
    {
        Count.Text = (int.Parse(Count.Text) + 1).ToString();
    }
}
