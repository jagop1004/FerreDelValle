using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;
using System.Text;
using WebApiFerreDelValle.Services;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);
//init variables and secrets
//TODO: agregar opcion para obtener los datos de variables de entorno de docker en vez de el json de configuracion
var secretKey = builder.Configuration["JwtSettings:SecretKey"];
var validIssuer = builder.Configuration["Validation:ValidIssuer"];
var validAudience = builder.Configuration["Validation:ValidAudience"];
var fBirdConnectionString = builder.Configuration["ConnectionStrings:Firebird"];
var fBaseCredentialsFileDirectory = Path.Combine(Directory.GetCurrentDirectory(),builder.Configuration["ConnectionStrings:Firebase"]);
var fBaseUrl = builder.Configuration["ConnectionStrings:FirebaseUrl"];

if (string.IsNullOrEmpty(secretKey))
{
    throw new InvalidOperationException("La clave secreta no está configurada.");
}
// Add services to the container.
// authentication config
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>{
        options.TokenValidationParameters = new TokenValidationParameters{
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = validIssuer,
            ValidAudience = validAudience,
            IssuerSigningKey= new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey))
        };
        options.Events = new JwtBearerEvents{
            OnMessageReceived = context => {
                context.Token = context.Request.Cookies["X-Access-Token"];
                return Task.CompletedTask;
            }
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddOpenApi();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpClient();
//singletons for dbs
builder.Services.AddSingleton(sp=>{
    var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
    return new FirebaseDb(fBaseCredentialsFileDirectory, fBaseUrl, httpClientFactory);
});
builder.Services.AddSingleton(sp=>{
    return new FirebirdDb(fBirdConnectionString);
});
//Init app
var app = builder.Build();
// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

//routes config
//login route
//TODO: agregar codificacion a los datos que son subidos y leidos de la base de datos de firebase para una capa
//mas de seguridad
app.MapPost("/api/login", async(FirebaseDb firebaseDb, [FromBody] LoginRequest request, HttpContext context)=>{
    MicroFbaseUsers result = await firebaseDb.ReadDataAsync<MicroFbaseUsers>(request.Email.Replace('.',','));
    if(request.Password != result.password) return Results.Unauthorized();
    string token = Functions.GenerateJwtToken(result.name, result.microId, builder.Configuration);
    var cookieOptions = new CookieOptions{
        HttpOnly = true,
        Secure = false,
        SameSite = SameSiteMode.Strict,
        Expires = DateTime.UtcNow.AddHours(2)
    };
    context.Response.Cookies.Append("X-Access-Token", token, cookieOptions);
    return Results.Ok(new{message = "Looged in succesfully"});
}).WithName("Login");

app.MapPost("/api/logout", async(HttpContext context) =>{
    var cookieOptions = new CookieOptions{
        HttpOnly = true,
        Secure = false,
        SameSite = SameSiteMode.Strict,
        Expires = DateTime.UtcNow.AddDays(-1)
    };
    context.Response.Cookies.Delete("X-Access-Token", cookieOptions);
    return Results.Ok(new {message = "Logged out succesfully"});
}).WithName("Logout");

//TODO:cambiar para poder obtener mas de 100
//TODO: hacer en async
app.MapGet("/microsip/inventario", async(ClaimsPrincipal user, FirebirdDb microDb) =>{
    //se obtienen solo 100 articulos por lo pronto
    var result = await Task.Run(()=>microDb.GetFullInventory());
    return Results.Ok(result);
})
.WithName("GetFullInventario")
.RequireAuthorization();

app.MapPost("/microsip/cotizacion", (ClaimsPrincipal user, FirebirdDb microDb, [FromBody] QuoteRequest request) =>{
    int userId = Convert.ToInt32(user.FindFirst("microId")?.Value);
    var result = microDb.PostQuote(userId, 
            Convert.ToInt32(request.articleId), 
            Convert.ToInt32(request.articleQty), 
            Convert.ToDouble(request.articlePrice));
    if(result.done) return Results.Ok(result);
    else return Results.Problem("Faild to upload Quote");
})
.WithName("PostQuote")
.RequireAuthorization();

app.MapGet("/test", (ClaimsPrincipal user ) => {
    var idMicrosip = user.FindFirst("microId")?.Value;

    return "Good" + idMicrosip;
})
.WithName("Test")
.RequireAuthorization();

app.Run();

//records structs replacement
public record LoginRequest(string Email, string Password);
public record MicroFbaseUsers(int microId, string name, string password);
public record QuoteRequest(string articleId, string articleQty, string articlePrice);


//TODO: ver si tener una lista precargade de los articulos que se venden en firebase para no tener que pedirlos todos 
//y solo preguntar en la peticion por el inventario de existencai y su imagen
