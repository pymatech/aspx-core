<%@ Page Language="C#" CodeFile="Custom.aspx.cs" Inherits="Fixtures.Custom" %>
<form id="form1" runat="server">
  <div title=" runat=not-an-attribute">literal</div>
  <script>const text = '<asp:Label ID="NotAControl" runat="server" />';</script>
</form>
