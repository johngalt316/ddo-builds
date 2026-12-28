using System.Net;
using System.Net.Http.Json;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DdoMeter;

internal static class MeterConnection
{
#if DDOMETER_STAGING && (!DH5 || DEV)
    public const string Origin="https://ddo-builds-staging.johngalt316.workers.dev";
    public const string Label="Unbalanced · DEV staging";
    const string FileName="staging.credential";
#else
    public const string Origin="https://ddo-builds.com";
    public const string Label="Unbalanced";
    const string FileName="account.credential";
#endif
    static readonly HttpClient Http=new(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false})
        {Timeout=TimeSpan.FromSeconds(20)};
    static readonly byte[] Purpose=Encoding.UTF8.GetBytes(Origin);
    static readonly string Vault=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DDOMeter","Credentials",FileName);
    internal record Account(string Username,string Device,long Expires);
    public static Account? Load()
    {
        try {
            var bytes=ProtectedData.Unprotect(File.ReadAllBytes(Vault),Purpose,DataProtectionScope.CurrentUser);
            var account=JsonSerializer.Deserialize<Account>(bytes);
            return account!=null && account.Expires>DateTimeOffset.UtcNow.ToUnixTimeSeconds()?account:null;
        }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException) { return null; }
    }
    static void Save(Account account)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Vault)!);
        var data=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(account),Purpose,DataProtectionScope.CurrentUser);
        File.WriteAllBytes(Vault,data);
    }
    public static async Task<Account> Connect(Action<string,string> show,CancellationToken cancel)
    {
        using var start=await Http.PostAsync(Origin+"/api/auth/device/start",null,cancel);
        if(start.StatusCode!=HttpStatusCode.Created) throw new InvalidOperationException("Account linking is unavailable on this server.");
        var result=await start.Content.ReadFromJsonAsync<JsonElement>(cancellationToken:cancel);
        var code=result.GetProperty("code").GetString()!;
        var device=result.GetProperty("device").GetString()!;
        if(!Regex.IsMatch(code,@"\A[a-f0-9]{64}\z") || !Regex.IsMatch(device,@"\A[a-f0-9]{64}\z"))
            throw new InvalidOperationException("Invalid pairing response.");
        cancel.ThrowIfCancellationRequested();
        show((code[..4]+" "+code[4..8]).ToUpperInvariant(),Origin+"/account#connect="+code);
        for(int i=0;i<100;i++)
        {
            await Task.Delay(3000,cancel);
            using var req=new HttpRequestMessage(HttpMethod.Get,Origin+"/api/auth/device");
            req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",device);
            using var res=await Http.SendAsync(req,cancel);
            if(res.StatusCode==HttpStatusCode.Accepted)continue;
            if(res.StatusCode!=HttpStatusCode.OK)break;
            var user=await res.Content.ReadFromJsonAsync<JsonElement>(cancellationToken:cancel);
            var account=new Account(user.GetProperty("username").GetString()!,device,user.GetProperty("expires").GetInt64());
            cancel.ThrowIfCancellationRequested();
            Save(account);
            return account;
        }
        throw new InvalidOperationException("Connection expired. Choose Connect Discord to try again.");
    }
}
