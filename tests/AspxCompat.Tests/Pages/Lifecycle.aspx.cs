using System;
using System.Web.UI;

namespace Fixtures
{
    public partial class Lifecycle : Page
    {
        protected void Page_Init(object sender, EventArgs e) { Result.Text = "I"; }
        protected void Page_Load(object sender, EventArgs e) { Result.Text += "L"; }
        protected void Update_Click(object sender, EventArgs e) { Result.Text += "C"; }
        protected void Page_PreRender(object sender, EventArgs e) { Result.Text += "P"; }
    }
}
