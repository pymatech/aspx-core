using System;
using System.Web.UI;

namespace Fixtures
{
    public partial class Styled : Page
    {
        protected void Apply_Click(object sender, EventArgs e)
        {
            Result.CssClass = "updated";
            Result.Text = Entry.Text;
        }
    }
}
