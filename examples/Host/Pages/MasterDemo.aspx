<%@ Page Language="C#" MasterPageFile="~/Site.Master" AutoEventWireup="true" CodeBehind="MasterDemo.aspx.cs" Inherits="Samples.MasterDemo" %>
<asp:Content ID="BodyContent" ContentPlaceHolderID="MainContent" runat="server">
    <section class="demo-section">
        <a class="back-link" href="/">&larr; All samples</a>
        <span class="eyebrow">COMPOSITION</span>
        <h1>Master page and postback</h1>
        <p class="page-intro">This page lives inside a shared master layout. Submit a name to trigger a page-level event and update the master status.</p>
        <div class="demo-card">
            <span class="card-label">TRY IT OUT</span>
            <label for="MainContent_Name">Your name</label>
            <div class="input-row">
                <asp:TextBox ID="Name" runat="server" CssClass="form-input" />
                <asp:Button ID="Submit" runat="server" CssClass="primary-action" Text="Show" OnClick="Submit_Click" />
            </div>
            <div class="feedback" aria-live="polite"><asp:Label ID="Message" runat="server" CssClass="result-text" /></div>
        </div>
    </section>
</asp:Content>
<asp:Content ID="Footer" ContentPlaceHolderID="FooterContent" runat="server">
    <p>This footer comes from the content page.</p>
</asp:Content>
