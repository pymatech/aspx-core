<%@ Page Language="C#" AutoEventWireup="true" CodeBehind="Styled.aspx.cs" Inherits="Fixtures.Styled" %>
<form id="form1" runat="server">
  <asp:TextBox ID="Entry" runat="server" CssClass="entry-control" />
  <asp:Button ID="Apply" runat="server" CssClass="button-control" Text="Apply" OnClick="Apply_Click" />
  <asp:Label ID="Result" runat="server" CssClass="notice &quot;highlight&quot;" Text="Ready" />
</form>
