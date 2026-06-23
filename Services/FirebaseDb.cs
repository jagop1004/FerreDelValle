using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;
using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace WebApiFerreDelValle.Services{
    public class FirebaseDb{
        private readonly string _credentialsPath;
        private readonly string _databaseUrl;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly GoogleCredential _googleCredentials;
        public FirebaseDb(string credentialsPath, string databaseUrl, IHttpClientFactory httpClientFactory){
            _credentialsPath = credentialsPath;
            _databaseUrl = databaseUrl.TrimEnd('/');
            _httpClientFactory = httpClientFactory;
            _googleCredentials = GoogleCredential.FromFile(_credentialsPath)
                .CreateScoped(
                        "https://googleapis.com",
                        "https://googleapis.com"
                );
            if(FirebaseApp.DefaultInstance == null){
                FirebaseApp.Create(new AppOptions(){
                    Credential = _googleCredentials
                });
            }
        }
        private async Task<string> GetAccesTokenAsync(){
            return await _googleCredentials.UnderlyingCredential.GetAccessTokenForRequestAsync(null);
        }
        public async Task<T?> ReadDataAsync<T>(string nodePath){
            string token = await GetAccesTokenAsync();
            string cleanPath = nodePath.TrimEnd('/');
            string url = $"{_databaseUrl}/{cleanPath}.json?accss_token={token}";
            var client = _httpClientFactory.CreateClient();
            var response = await client.GetAsync(url);
            if(!response.IsSuccessStatusCode) return default;
            string jsonResult = await response.Content.ReadAsStringAsync();
            if(string.IsNullOrEmpty(jsonResult) || jsonResult.Trim() == null) return default;
            return JsonSerializer.Deserialize<T>(jsonResult, new JsonSerializerOptions{
                PropertyNameCaseInsensitive = true
            });
        }

    }
}
