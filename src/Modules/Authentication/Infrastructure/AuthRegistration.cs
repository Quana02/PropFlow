using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using PropFlow.Modules.Authentication.Application;
using PropFlow.Modules.Authentication.Infrastructure.Persistence;
using PropFlow.Modules.Authentication.Presentation;
using PropFlow.Modules.Authentication.Contracts;
using PropFlow.Modules.Authentication.Application.PrivilegedActions;

namespace PropFlow.Modules.Authentication.Infrastructure;

public static class AuthRegistration
{
    public static IServiceCollection AddPropFlowAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AuthPolicy>().BindConfiguration("Authentication")
            .Validate(policy => !string.IsNullOrWhiteSpace(policy.Issuer) && !string.IsNullOrWhiteSpace(policy.Audience)
                && !string.IsNullOrWhiteSpace(policy.PrivateKeyPem) && !string.IsNullOrWhiteSpace(policy.OtpHashKey),
                "Configure Authentication issuer, audience, RSA private key and OTP hash key through the environment or secret provider.")
            .Validate(policy => new[] { policy.AccessMinutes, policy.RefreshDays, policy.OtpMinutes, policy.OtpAttempts, policy.ResendSeconds, policy.SendsPerHour, policy.LockoutFailures, policy.LockoutMinutes }.All(x => x > 0),
                "Authentication policy values must be positive.").ValidateOnStart();
        services.AddOptions<AuthMailOptions>().BindConfiguration("Authentication:Mail")
            .Validate(mail => !string.IsNullOrWhiteSpace(mail.Host) && !string.IsNullOrWhiteSpace(mail.From) && mail.Port is >= 1 and <= 65535,
                "Configure Authentication:Mail host, sender and TLS SMTP port.").ValidateOnStart();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<AuthPolicy>>().Value);
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<AuthMailOptions>>().Value);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<AuthSecrets>();
        services.AddSingleton<IAuthSecrets>(sp => sp.GetRequiredService<AuthSecrets>());
        services.AddSingleton<AuthEmailQueue>();
        services.AddSingleton<IAuthEmail>(sp => sp.GetRequiredService<AuthEmailQueue>());
        services.AddHostedService(sp => sp.GetRequiredService<AuthEmailQueue>());
        services.AddSingleton<IAccountEmailDetachedSender, AccountEmailDetachedSender>();
        services.AddHostedService<AuthEmailNoticeDispatcher>();
        services.AddScoped<IAuthStore, AuthStore>();
        services.AddScoped<IAccountSessionRevocation, AccountSessionRevocation>();
        services.AddScoped<IInternalAccountDirectory, InternalAccountDirectory>();
        services.AddScoped<IAuditActorLookup, InternalAccountDirectory>();
        services.AddScoped<IPrivilegedActionOtp, PrivilegedActionOtp>();
        services.AddScoped<AuthUseCases>();
        services.AddScoped<AccountAvatarUseCases>();
        services.AddScoped<IInternalAccountProfiles>(sp => sp.GetRequiredService<AuthUseCases>());
        services.AddScoped<IAccountNotificationDirectory, AccountNotificationDirectory>();
        services.AddScoped<IResidentProfileEmailChange>(sp => sp.GetRequiredService<AuthUseCases>());
        services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
        services.Configure<ApiBehaviorOptions>(options => options.InvalidModelStateResponseFactory = context =>
        {
            var invalidEntries = context.ModelState.Where(x => x.Value?.Errors.Count > 0).ToArray();
            var hasJsonPathError = invalidEntries.Any(x => x.Key.StartsWith("$.", StringComparison.Ordinal));
            var errors = invalidEntries
                .Where(x => !hasJsonPathError || !string.Equals(x.Key, "request", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(
                    x => x.Key,
                    x => hasJsonPathError
                        ? new[] { "Thông tin không hợp lệ. Vui lòng kiểm tra định dạng và độ dài." }
                        : x.Value!.Errors.Select(error => string.IsNullOrWhiteSpace(error.ErrorMessage)
                            ? "Thông tin không hợp lệ. Vui lòng kiểm tra định dạng và độ dài."
                            : error.ErrorMessage).Distinct().ToArray());
            var problem = new ValidationProblemDetails(errors) { Status = 400, Title = "Vui lòng kiểm tra thông tin đã nhập." };
            problem.Extensions["code"] = "validation_failed";
            problem.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
            return new BadRequestObjectResult(problem);
        });
        services.AddAntiforgery();
        services.AddOptions<AntiforgeryOptions>().Configure<AuthPolicy>((options, policy) =>
        {
            options.HeaderName = "X-CSRF-TOKEN";
            options.Cookie.Name = "__Secure-PropFlow.Csrf";
            options.Cookie.Path = "/api/v1/auth";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = policy.CrossSiteCookie ? SameSiteMode.None : SameSiteMode.Strict;
        });
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddScoped<IAccessSessionReader, AccessSessionReader>();
        services.AddScoped<AccessTokenStateValidator>();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure<AuthSecrets, AuthPolicy>((options, crypto, policy) =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new()
            {
                ValidateIssuer = true, ValidIssuer = policy.Issuer, ValidateAudience = true, ValidAudience = policy.Audience,
                ValidateIssuerSigningKey = true, IssuerSigningKey = crypto.SigningKey, ValidateLifetime = true,
                RequireSignedTokens = true, ValidAlgorithms = [SecurityAlgorithms.RsaSha256], ClockSkew = TimeSpan.Zero,
                NameClaimType = "name", RoleClaimType = "role"
            };
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    if ((context.HttpContext.Request.Path.StartsWithSegments("/hubs/maintenance") ||
                         context.HttpContext.Request.Path.StartsWithSegments("/hubs/service-requests") ||
                         context.HttpContext.Request.Path.StartsWithSegments("/hubs/remote-online-sign") ||
                         context.HttpContext.Request.Path.StartsWithSegments("/hubs/resident-notifications") ||
                         context.HttpContext.Request.Path.StartsWithSegments("/hubs/notifications") ||
                         context.HttpContext.Request.Path.StartsWithSegments("/hubs/support-chat") ||
                         context.HttpContext.Request.Path.StartsWithSegments("/hubs/directories") ||
                         context.HttpContext.Request.Path.StartsWithSegments("/hubs/emergency-calls") ||
                         context.HttpContext.Request.Path.StartsWithSegments("/hubs/announcements")) &&
                        context.Request.Query.TryGetValue("access_token", out var accessToken))
                    {
                        context.Token = accessToken;
                    }

                    return Task.CompletedTask;
                },
                OnTokenValidated = async context =>
                {
                    if (context.Principal is null ||
                        !await context.HttpContext.RequestServices.GetRequiredService<AccessTokenStateValidator>()
                            .IsCurrentAsync(context.Principal, context.HttpContext.RequestAborted))
                    {
                        context.Fail("Account access has changed or is no longer active.");
                    }
                },
                OnChallenge = async context =>
                {
                    context.HandleResponse();
                    context.Response.Headers.WWWAuthenticate = "Bearer";
                    await Results.Problem(statusCode: 401, title: "Vui lòng đăng nhập để tiếp tục.", extensions: new Dictionary<string, object?> { ["code"] = "unauthorized" }).ExecuteAsync(context.HttpContext);
                },
                OnForbidden = context => Results.Problem(statusCode: 403, title: "Bạn không có quyền thực hiện thao tác này.", extensions: new Dictionary<string, object?> { ["code"] = "forbidden" }).ExecuteAsync(context.HttpContext)
            };
        });
        services.AddAuthorization();
        return services;
    }
}
