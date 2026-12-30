<%@ Page Title="A & B" Language="C#" MasterPageFile="~/Modern.master" CodeBehind="Modern.aspx.cs" Inherits="Fixtures.Modern" %>
<%-- a comment outside Content --%>
<asp:Content ContentPlaceHolderID="MainContent" runat="server">
    <h2><%: Title %>.</h2>
    <p><%= "<em>raw</em>" %></p>
    <p><%: new System.Web.HtmlString("<b>trusted</b>") %></p>
    <p><%: Scoped.Helper() %></p>
</asp:Content>
