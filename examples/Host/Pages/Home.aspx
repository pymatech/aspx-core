<%@ Page Language="C#" MasterPageFile="~/Site.Master" AutoEventWireup="true" CodeBehind="Home.aspx.cs" Inherits="Samples.Home" %>
<asp:Content ID="BodyContent" ContentPlaceHolderID="MainContent" runat="server">
    <section class="hero">
        <span class="eyebrow"><span aria-hidden="true"></span> WEB FORMS, MEET .NET 10</span>
        <h1>Old pages.<br /> <span>New possibilities.</span></h1>
        <p>Explore a growing set of Web Forms capabilities running on the ASPX Core compatibility prototype.</p>
        <a class="hero-link" href="#samples">Explore the samples <span aria-hidden="true">&darr;</span></a>
    </section>
    <section id="samples" class="samples-section">
        <div class="section-heading">
            <div>
                <span class="eyebrow">THE PLAYGROUND</span>
                <h2>Explore the samples</h2>
                <p>Small examples, each exercising a piece of the compatibility layer.</p>
            </div>
            <span class="section-count">04 / SAMPLES</span>
        </div>
        <div class="sample-grid">
            <a class="sample-card" href="/Greeting.aspx">
                <span class="card-icon" aria-hidden="true">01</span>
                <span class="card-title">Greeting <span aria-hidden="true">&rarr;</span></span>
                <span class="card-description">Try text input, HTML encoding, and a button postback.</span>
                <span class="card-tag">FORM CONTROLS</span>
            </a>
            <a class="sample-card" href="/Counter.aspx">
                <span class="card-icon card-icon-purple" aria-hidden="true">02</span>
                <span class="card-title">Counter <span aria-hidden="true">&rarr;</span></span>
                <span class="card-description">See designer fields and state carried across postbacks.</span>
                <span class="card-tag">STATE &amp; EVENTS</span>
            </a>
            <a class="sample-card" href="/MasterDemo.aspx">
                <span class="card-icon card-icon-blue" aria-hidden="true">03</span>
                <span class="card-title">Master page <span aria-hidden="true">&rarr;</span></span>
                <span class="card-description">Explore master code-behind, shared controls, and page events.</span>
                <span class="card-tag">COMPOSITION</span>
            </a>
            <a class="sample-card" href="/SessionDemo.aspx">
                <span class="card-icon" aria-hidden="true">04</span>
                <span class="card-title">Session <span aria-hidden="true">&rarr;</span></span>
                <span class="card-description">Server expressions, page titles, and in-process session state.</span>
                <span class="card-tag">SERVER STATE</span>
            </a>
        </div>
    </section>
</asp:Content>
