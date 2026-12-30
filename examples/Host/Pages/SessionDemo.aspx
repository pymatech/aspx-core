<%@ Page Title="Session & expressions" Language="C#" MasterPageFile="~/Site.Master" AutoEventWireup="true" CodeBehind="SessionDemo.aspx.cs" Inherits="Samples.SessionDemo" %>
<asp:Content ID="BodyContent" ContentPlaceHolderID="MainContent" runat="server">
    <%-- This comment is never sent to the browser. --%>
    <section class="demo-section">
        <a class="back-link" href="/">&larr; All samples</a>
        <span class="eyebrow">SERVER STATE</span>
        <h1><%: Title %></h1>
        <p class="page-intro">The visit count lives in server-side session state, so it survives leaving the page.</p>
        <div class="demo-card">
            <span class="card-label">THIS SESSION</span>
            <p>Visits: <strong><%= Visits %></strong></p>
            <p>Started: <%: Session["Started"] %></p>
            <div class="input-row">
                <asp:Button ID="Again" runat="server" CssClass="primary-action" Text="Post back" />
            </div>
        </div>
    </section>
</asp:Content>
