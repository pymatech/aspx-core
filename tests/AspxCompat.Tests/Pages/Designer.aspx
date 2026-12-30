<%@ Page Language="C#" AutoEventWireup="true" CodeBehind="Designer.aspx.cs" Inherits="Fixtures.DesignerPage" %>
<form id="form1" runat="server">
  <asp:TextBox ID="Input" runat="server" />
  <asp:Button ID="Submit" runat="server" Text="Apply" OnClick="Submit_Click" />
  <asp:Label ID="Output" runat="server" />
</form>
