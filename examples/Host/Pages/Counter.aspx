<%@ Page Language="C#" AutoEventWireup="true" CodeBehind="Counter.aspx.cs" Inherits="Counter" %>
<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="utf-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1" />
    <link rel="icon" href="data:," />
    <link rel="stylesheet" href="/css/site.css" />
    <title>Counter | ASPX Core</title>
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
        <span class="eyebrow">STATE &amp; EVENTS</span>
        <h1>Make it count.</h1>
        <p class="page-intro">Each click posts back to the server. The count is restored from protected page state.</p>
        <div class="demo-card">
            <span class="card-label">CURRENT COUNT</span>
            <div class="metric-value" aria-live="polite"><asp:Label ID="Count" runat="server" /></div>
            <asp:Button ID="Increment" runat="server" CssClass="primary-action" Text="Add one" OnClick="Increment_Click" />
        </div>
    </main>
    <footer class="site-footer"><p>Experimental compatibility runtime.</p></footer>
</form>
</body>
</html>
