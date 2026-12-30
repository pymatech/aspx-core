<%@ Page Language="C#" AutoEventWireup="true" CodeBehind="Binding.aspx.cs" Inherits="Fixtures.Binding" %>
<form id="form1" runat="server">
  <asp:ListView ID="Rows" runat="server" ItemType="Fixtures.Row">
    <EmptyDataTemplate><p>No rows</p></EmptyDataTemplate>
    <LayoutTemplate><ul><asp:PlaceHolder ID="itemPlaceholder" runat="server" /></ul></LayoutTemplate>
    <ItemTemplate><li><%#: Item.Name %></li></ItemTemplate>
  </asp:ListView>
  <asp:DropDownList ID="Colors" runat="server" />
  <asp:TextBox ID="Amount" runat="server" />
  <asp:RangeValidator ID="AmountRange" runat="server" ControlToValidate="Amount" Type="Integer" MinimumValue="1" MaximumValue="10" ErrorMessage="Out of range" />
  <asp:Label ID="Result" runat="server" />
  <asp:Button ID="Submit" runat="server" Text="Go" OnClick="Submit_Click" />
</form>
