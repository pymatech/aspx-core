using System;
using System.Linq;
using System.Web.UI;

namespace Fixtures
{
    public class Row
    {
        public string Name { get; set; }
    }

    public partial class Binding : Page
    {
        protected void Page_Load(object sender, EventArgs e)
        {
            var count = Convert.ToInt32(RouteData.Values["count"]);
            Rows.DataSource = Enumerable.Range(1, count).Select(i => new Row { Name = "<row " + i + ">" });
            Rows.DataBind();
            if (!IsPostBack)
            {
                Colors.DataSource = new[] { "Red", "Blue" };
                Colors.DataBind();
            }
        }

        protected void Submit_Click(object sender, EventArgs e)
        {
            if (!IsValid)
            {
                Result.Text = "invalid";
                return;
            }
            if (Amount.Text == "1")
                Response.Redirect(GetRouteUrl("Rows", new { count = 0 }));
            Result.Text = Colors.SelectedValue;
        }
    }
}
