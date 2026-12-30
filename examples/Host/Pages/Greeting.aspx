<%@ Page Language="C#" AutoEventWireup="true" CodeFile="Greeting.aspx.cs" Inherits="Greeting" %>
<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="utf-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1" />
    <link rel="icon" href="data:," />
    <link rel="stylesheet" href="/css/site.css" />
    <title>Greeting | ASPX Core</title>
</head>
<body>
<form id="form1" runat="server">
    <header class="site-header">
        <div class="header-inner">
            <a class="brand" href="/"><span class="brand-mark" aria-hidden="true">&lt;/&gt;</span><span>ASPX Core <small>Compatibility playground</small></span></a>
            <nav class="site-nav" aria-label="Sample pages"><a href="/">Home</a><a href="/Greeting.aspx">Greeting</a><a href="/Counter.aspx">Counter</a><a href="/MasterDemo.aspx">Master page</a></nav>
            <span class="status-badge"><span aria-hidden="true"></span> Proof of concept</span>
        </div>
    </header>
    <main class="page-content demo-section">
        <a class="back-link" href="/">&larr; All samples</a>
        <span class="eyebrow">FORM CONTROLS</span>
        <h1>Say hello to postbacks.</h1>
        <p class="page-intro">A familiar Web Forms interaction: enter a name, submit the form, and let the code-behind respond.</p>
        <div class="demo-card">
            <span class="card-label">TRY IT OUT</span>
            <label for="Name">Your name</label>
            <div class="input-row">
                <asp:TextBox ID="Name" runat="server" CssClass="form-input" />
                <asp:Button ID="Submit" runat="server" CssClass="primary-action" Text="Greet" OnClick="Submit_Click" />
            </div>
            <div class="feedback" aria-live="polite"><asp:Label ID="Message" runat="server" CssClass="result-text" /></div>
        </div>
    </main>
    <footer class="site-footer"><p>Experimental compatibility runtime.</p></footer>
</form>
</body>
</html>
