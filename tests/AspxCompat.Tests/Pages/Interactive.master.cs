using System;
using System.Web.UI;

namespace Fixtures
{
    public partial class InteractiveMaster : MasterPage
    {
        public string Trace = "";
        protected void Page_Init(object sender, EventArgs e) { Trace += "MI "; }
        protected void Page_Load(object sender, EventArgs e) { Trace += "ML "; }
        protected void MasterButton_Click(object sender, EventArgs e)
        {
            if (MainContent.ID != "MainContent" || Page.Master != this)
                throw new InvalidOperationException("Master was not bound to its page and placeholder.");
            Trace += "MC ";
        }
        protected void Page_PreRender(object sender, EventArgs e) { Trace += "MP"; Status.Text = Trace; }
    }
}
