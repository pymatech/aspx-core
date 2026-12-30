using AspxCompat;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAspxCompatibility(options =>
{
    options.SetApplicationRoot(Path.Combine(builder.Environment.ContentRootPath, "Pages"));
    options.AddPage("/", Path.Combine(builder.Environment.ContentRootPath, "Pages/Home.aspx"));
    options.AddPage("/Default.aspx", Path.Combine(builder.Environment.ContentRootPath, "Pages/Home.aspx"));
    options.AddPage("/Greeting.aspx", Path.Combine(builder.Environment.ContentRootPath, "Pages/Greeting.aspx"));
    options.AddPage("/Counter.aspx", Path.Combine(builder.Environment.ContentRootPath, "Pages/Counter.aspx"));
    options.AddPage("/MasterDemo.aspx", Path.Combine(builder.Environment.ContentRootPath, "Pages/MasterDemo.aspx"));
    options.AddPage("/SessionDemo.aspx", Path.Combine(builder.Environment.ContentRootPath, "Pages/SessionDemo.aspx"));
    options.EnableSession(session => session["Started"] = DateTime.Now);
});

var app = builder.Build();
app.UseStaticFiles();
app.UseAspxCompatibility();
app.Run();
