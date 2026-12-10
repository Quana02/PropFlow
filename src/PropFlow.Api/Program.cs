using PropFlow.Api.Composition.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.SignalR;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using PropFlow.Modules.Authentication.Infrastructure;
using PropFlow.Modules.Authentication.Presentation;
using PropFlow.Modules.Residents.Contracts;
using PropFlow.Modules.Residents.Infrastructure;
using PropFlow.Modules.Administration.Application.InternalAccounts;
using PropFlow.Modules.Administration.Contracts;
using PropFlow.Modules.Administration.Domain.Permissions;
using PropFlow.Modules.Administration.Domain.Roles;
using PropFlow.Modules.Administration.Infrastructure;
using PropFlow.Modules.AiClassification.Infrastructure.Persistence;
using PropFlow.Modules.AiClassification.Application.ServiceRequestClassification;
using PropFlow.Modules.AiClassification.Infrastructure;
using PropFlow.Modules.AiRecommendation.Infrastructure.Persistence;
using PropFlow.Modules.AiRecommendation.Application.ServiceRequestRecommendation;
using PropFlow.Modules.AiRecommendation.Infrastructure;
using PropFlow.Modules.Administration.Infrastructure.Persistence;
using PropFlow.Modules.Apartments.Infrastructure.Persistence;
using PropFlow.Modules.Authentication.Infrastructure.Persistence;
using PropFlow.Modules.Billing.Infrastructure.Persistence;
using PropFlow.Modules.Complaints.Infrastructure.Persistence;
using PropFlow.Modules.Communication.Infrastructure.Persistence;
using PropFlow.Modules.Maintenance.Infrastructure.Persistence;
using PropFlow.Modules.Maintenance.Application;
using PropFlow.Modules.Maintenance.Contracts;
using PropFlow.Modules.Maintenance.Presentation;
using PropFlow.Modules.Maintenance.Infrastructure.Storage;
using PropFlow.Modules.Payments.Infrastructure.Persistence;
using PropFlow.Modules.Payments.Contracts;
using PropFlow.Modules.Payments.Application.Finance;
using PropFlow.Modules.Payments.Infrastructure.Finance;
using PropFlow.Modules.Payments.Application.PaymentSettings;
using PropFlow.Modules.Payments.Infrastructure.PaymentSettings;
using PropFlow.Modules.Payments.Infrastructure.ResidentPayments;
using PropFlow.Modules.Payments.Presentation;
using PropFlow.Modules.Billing.Contracts;
using PropFlow.Modules.Billing.Application.Finance;
using PropFlow.Modules.Billing.Infrastructure.Finance;
using PropFlow.Modules.PropertyAssets.Infrastructure.Persistence;
using PropFlow.Modules.Residents.Infrastructure.Persistence;
using PropFlow.Modules.Residents.Presentation;
using PropFlow.Modules.ServiceRequests.Infrastructure.Persistence;
using PropFlow.Modules.Apartments.Contracts;
using PropFlow.Modules.Apartments.Infrastructure;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Infrastructure;
using PropFlow.Modules.ServiceRequests.Contracts;
using PropFlow.Modules.ServiceRequests.Application;
using PropFlow.Modules.ServiceRequests.Application.SubmitServiceRequest;
using PropFlow.Modules.ServiceRequests.Application.ListResidentServiceRequests;
using PropFlow.Modules.ServiceRequests.Application.GetResidentServiceRequest;
using PropFlow.Modules.ServiceRequests.Application.RateResidentServiceRequest;
using PropFlow.Modules.ServiceRequests.Application.WorkAssignedServiceRequests;
using PropFlow.Modules.ServiceRequests.Infrastructure;
using PropFlow.Modules.ServiceRequests.Infrastructure.SubmitServiceRequest;
using PropFlow.Modules.ServiceRequests.Presentation;
using PropFlow.Api.Serialization;
using PropFlow.Modules.Reporting.Application.AdministrationOverview;
using Npgsql;
using PropFlow.Api.Composition;
using PropFlow.Shared;
using CloudinaryDotNet;
using PropFlow.Modules.AiChatbot.Contracts;
using PropFlow.Modules.AiChatbot.Application;
using PropFlow.Modules.AiChatbot.Infrastructure;
using PropFlow.Modules.AiChatbot.Infrastructure.Persistence;
using PropFlow.Modules.Communication.Contracts;
using PropFlow.Modules.Communication.Application.SupportChat;
using PropFlow.Modules.Communication.Infrastructure;
using PropFlow.Modules.Communication.Presentation;

var builder = WebApplication.CreateBuilder(args);
var knownProxyAddresses = builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [];
builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor |
        Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    foreach (var address in knownProxyAddresses) options.KnownProxies.Add(System.Net.IPAddress.Parse(address));
});
var protection = builder.Services.AddDataProtection().SetApplicationName("PropFlow");
var protectionPath = builder.Configuration["DataProtection:KeyPath"];
if (!string.IsNullOrWhiteSpace(protectionPath))
    protection.PersistKeysToFileSystem(Directory.CreateDirectory(protectionPath));
else if (builder.Environment.IsProduction())
    throw new InvalidOperationException("Cần cấu hình DataProtection:KeyPath trên ổ lưu trữ bền vững của máy chủ.");
builder.Services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(options =>
    options.JsonSerializerOptions.Converters.Insert(0, new FlexibleEnumJsonConverterFactory()));

builder.Services.AddOptions<DatabaseConnectionOptions>()
    .BindConfiguration("ConnectionStrings")
    .Validate(options => !string.IsNullOrWhiteSpace(options.PropFlowDatabase),
        "Connection string 'PropFlowDatabase' must be configured through the environment or secret provider.")
    .ValidateOnStart();

var cloudinaryOptions = builder.Services.AddOptions<CloudinaryOptions>()
    .BindConfiguration("Cloudinary")
    .Validate(options => !string.IsNullOrWhiteSpace(options.CloudName)
                        && !string.IsNullOrWhiteSpace(options.ApiKey)
                        && !string.IsNullOrWhiteSpace(options.ApiSecret),
        "Cloudinary phải được cấu hình bằng User Secrets hoặc secret provider.");
if (!builder.Environment.IsEnvironment("Testing"))
    cloudinaryOptions.ValidateOnStart();

builder.Services.AddSingleton(services =>
{
    var options = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<CloudinaryOptions>>().Value;
    return new Cloudinary(new Account(options.CloudName, options.ApiKey, options.ApiSecret));
});
builder.Services.AddHttpClient("MaintenanceEvidenceCloudinary", client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHttpClient("AccountAvatarCloudinary", client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient("BuildingWeatherGeocoding", client => { client.BaseAddress = new Uri("https://geocoding-api.open-meteo.com/"); client.Timeout = TimeSpan.FromSeconds(8); });
builder.Services.AddHttpClient("BuildingWeatherForecast", client => { client.BaseAddress = new Uri("https://api.open-meteo.com/"); client.Timeout = TimeSpan.FromSeconds(8); });
builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Contracts.ICurrentBuildingLocation, PropFlow.Modules.PropertyAssets.Infrastructure.CurrentBuildingLocationReader>();
builder.Services.AddScoped<PropFlow.Api.Composition.CurrentBuildingWeatherService>();
builder.Services.AddScoped<PropFlow.Modules.Authentication.Application.IAccountAvatarStorage, PropFlow.Api.Composition.CloudinaryAccountAvatarStorage>();

// Authentication and Administration share one scoped connection so their
// account-provisioning workflow can commit atomically across module DbContexts.
builder.Services.AddScoped(services => new NpgsqlConnection(
    services.GetRequiredService<IConfiguration>().GetConnectionString("PropFlowDatabase")));

builder.Services.AddDbContext<AiChatbotDbContext>((services, options) => options.UseNpgsql(
    services.GetRequiredService<IConfiguration>().GetConnectionString("PropFlowDatabase"),
    npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "ai_chatbot")));
builder.Services.AddScoped<KnowledgeDocuments>();
builder.Services.AddScoped<PropFlow.Modules.Administration.Infrastructure.SupportContacts.SupportContactSettings>();
builder.Services.AddScoped<IKnowledgeDocuments>(services => services.GetRequiredService<KnowledgeDocuments>());
builder.Services.AddScoped<IPublishedKnowledgeSource>(services => services.GetRequiredService<KnowledgeDocuments>());
builder.Services.AddOptions<ChatAiOptions>().BindConfiguration("AiChatbot:Gemini")
    .Validate(options => options.Valid, "Cấu hình AI chatbot không hợp lệ.").ValidateOnStart();
builder.Services.AddHttpClient("ResidentChatGemini", client => client.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddSingleton<IChatAi, GeminiChat>();
builder.Services.AddHttpClient("ServiceRequestGemini", (services, client) =>
{
    var options = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ChatAiOptions>>().Value;
    client.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
    client.MaxResponseContentBufferSize = 512 * 1024;
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped(services =>
{
    var options = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ChatAiOptions>>().Value;
    return new GeminiStructuredClient(services.GetRequiredService<IHttpClientFactory>().CreateClient("ServiceRequestGemini"),
        options.ApiKey, options.AnswerModel, options.Ready);
});
builder.Services.AddScoped<IServiceRequestClassifier, GeminiServiceRequestClassifier>();
builder.Services.AddScoped<PropFlow.Modules.AiClassification.Application.ResidentDraftReview.IResidentDraftReviewer, GeminiResidentDraftReviewer>();
builder.Services.AddScoped<ResidentServiceRequestDraftChecker>();
builder.Services.AddScoped<IServiceRequestAdvisor, GeminiServiceRequestAdvisor>();
builder.Services.AddScoped<PropFlow.Modules.Billing.Contracts.IUtilityConsumptionSource, PropFlow.Modules.Billing.Infrastructure.Finance.UtilityConsumptionSource>();
builder.Services.AddOptions<PropFlow.Modules.AiRecommendation.Application.UtilityConsumption.UtilityInsightOptions>()
    .BindConfiguration("UtilityInsights")
    .Validate(x => x.MinimumHistory is >= 6 and <= 24 && x.AiRequestsPerUserDay > 0 && x.AiRequestsPerDay > 0
        && x.Confidence is > 50 and < 100 && x.MediumDeviation > 0 && x.HighDeviation > x.MediumDeviation
        && x.MinimumRelativeChange > 0 && x.MinimumElectricityChange > 0 && x.MinimumWaterChange > 0, "Cấu hình phân tích điện nước không hợp lệ.")
    .ValidateOnStart();
builder.Services.AddSingleton(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PropFlow.Modules.AiRecommendation.Application.UtilityConsumption.UtilityInsightOptions>>().Value);
builder.Services.AddSingleton<PropFlow.Modules.AiRecommendation.Application.UtilityConsumption.IUtilitySpikeModel, PropFlow.Modules.AiRecommendation.Infrastructure.UtilityConsumption.MlNetUtilitySpikeModel>();
builder.Services.AddScoped<PropFlow.Modules.AiRecommendation.Application.UtilityConsumption.UtilityConsumptionAnalyzer>();
builder.Services.AddScoped<PropFlow.Modules.AiRecommendation.Application.UtilityConsumption.IUtilityExplanation, PropFlow.Modules.AiRecommendation.Infrastructure.UtilityConsumption.GeminiUtilityExplanation>();
builder.Services.AddScoped<PropFlow.Modules.AiRecommendation.Infrastructure.UtilityConsumption.UtilityInsights>();
builder.Services.AddScoped<IUtilityReadingSavedConsumer, PropFlow.Modules.AiRecommendation.Infrastructure.UtilityConsumption.UtilityReadingAlert>();
builder.Services.AddScoped<PropFlow.Modules.AiRecommendation.Application.UtilityConsumption.IUtilityAlertRecipients, ManagerNotificationRecipients>();
builder.Services.AddScoped<UtilityReadingDispatcher>();
builder.Services.AddHostedService<UtilityReadingWorker>();
builder.Services.AddControllers().AddApplicationPart(typeof(PropFlow.Modules.AiRecommendation.Presentation.UtilityConsumptionController).Assembly);
builder.Services.AddHostedService<PropFlow.Modules.AiRecommendation.Infrastructure.UtilityConsumption.UtilityNoticeWorker>();
builder.Services.AddOptions<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.FacilityWeekendNoticeOptions>()
    .BindConfiguration("FacilityRecommendations:WeekendNotice")
    .Validate(x => x.PollSeconds is >= 30 and <= 300 && x.StartsAt <= x.EndsAt, "Giờ hoặc chu kỳ nhắc tiện ích cuối tuần không hợp lệ.")
    .ValidateOnStart();
builder.Services.AddSingleton(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.FacilityWeekendNoticeOptions>>().Value);
builder.Services.AddScoped<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.IFacilityWeekendNoticeDelivery, FacilityWeekendNoticeDelivery>();
builder.Services.AddScoped<PropFlow.Modules.AiRecommendation.Infrastructure.FacilityDiscovery.FacilityWeekendNotices>();
builder.Services.AddHostedService<PropFlow.Modules.AiRecommendation.Infrastructure.FacilityDiscovery.FacilityWeekendNoticeWorker>();
builder.Services.AddScoped<ManagerServiceRequestClassification>();
builder.Services.AddScoped<ManagerServiceRequestRecommendation>();
builder.Services.AddScoped<IAssignedServiceRequestRecommendationSource, AssignedServiceRequestRecommendationSource>();
builder.Services.AddScoped<IResidentKnowledgeSearch, ResidentKnowledgeSearch>();
builder.Services.AddScoped<IChatResidentScope, ChatResidentScope>();
builder.Services.AddScoped<ResidentChat>();
builder.Services.AddScoped<KnowledgeIndex>();
builder.Services.AddHostedService<KnowledgeIndexWorker>();
builder.Services.AddScoped<ISupportChatActors, SupportChatActors>();
builder.Services.AddScoped<ISupportChat, SupportChatService>();
builder.Services.AddScoped<PropFlow.Modules.Communication.Application.EmergencyCalls.IEmergencyCalls, EmergencyCallService>();
builder.Services.AddSingleton<PropFlow.Modules.Communication.Application.EmergencyCalls.IEmergencyCallRealtime, EmergencyCallRealtime>();
builder.Services.AddSingleton<EmergencyFrameGate>();
builder.Services.AddOptions<EmergencyRtcOptions>().BindConfiguration("Communication:EmergencyCalls").Validate(x => x.Valid, "Cấu hình cuộc gọi khẩn cấp không hợp lệ.").ValidateOnStart();
builder.Services.AddScoped<PropFlow.Modules.Communication.Application.EmergencyCalls.IEmergencyRtcConfiguration, EmergencyRtcConfigurationProvider>();
builder.Services.AddHostedService<EmergencyCallDispatchWorker>();
builder.Services.AddSingleton<ISupportChatRealtime, SupportChatRealtime>();
builder.Services.AddSingleton<SupportChatFrameGate>();
builder.Services.AddHostedService<SupportChatDispatchWorker>();
builder.Services.AddScoped<AuditCapture>();
builder.Services.AddScoped<SystemAuditInterceptor>();
builder.Services.AddScoped<ISystemAuditWriter, SystemAuditWriter>();

// Register Batch 1 DbContexts with schema-specific migration history tables
builder.Services.AddDbContext<PropertyAssetsDbContext>((services, options) =>
    options.AddInterceptors(services.GetRequiredService<SystemAuditInterceptor>()).UseNpgsql(
        services.GetRequiredService<NpgsqlConnection>(),
        npgsql => npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            "property_assets")));

builder.Services.AddDbContext<ApartmentsDbContext>((services, options) =>
    options.AddInterceptors(services.GetRequiredService<SystemAuditInterceptor>()).UseNpgsql(
        services.GetRequiredService<NpgsqlConnection>(),
        npgsql => npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            "apartments")));

builder.Services.AddDbContext<AuthenticationDbContext>((services, options) =>
    options.AddInterceptors(services.GetRequiredService<SystemAuditInterceptor>()).UseNpgsql(
        services.GetRequiredService<NpgsqlConnection>(),
        npgsql => npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            "auth")));

builder.Services.AddDbContext<ResidentsDbContext>((services, options) =>
    options.AddInterceptors(services.GetRequiredService<SystemAuditInterceptor>()).UseNpgsql(
        services.GetRequiredService<NpgsqlConnection>(),
        npgsql => npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            "residents")));

builder.Services.AddDbContext<AdministrationDbContext>((services, options) =>
    options.AddInterceptors(services.GetRequiredService<SystemAuditInterceptor>()).UseNpgsql(
        services.GetRequiredService<NpgsqlConnection>(),
        npgsql => npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            "administration")));

builder.Services.AddDbContext<ServiceRequestsDbContext>((services, options) =>
    options.AddInterceptors(services.GetRequiredService<SystemAuditInterceptor>()).UseNpgsql(
        services.GetRequiredService<IConfiguration>().GetConnectionString("PropFlowDatabase"),
        npgsql => npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            "service_requests")));

builder.Services.AddDbContext<ComplaintsDbContext>((services, options) =>
    options.AddInterceptors(
        services.GetRequiredService<SystemAuditInterceptor>())
    .UseNpgsql(
        services.GetRequiredService<NpgsqlConnection>(),
        npgsql => npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            "complaints")));

builder.Services.AddDbContext<PropFlow.Modules.RemoteOnlineSign.Infrastructure.Persistence.RemoteOnlineSignDbContext>((services, options) =>
    options.AddInterceptors(services.GetRequiredService<SystemAuditInterceptor>()).UseNpgsql(
        services.GetRequiredService<NpgsqlConnection>(),
        npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "remote_online_sign")));
builder.Services.AddHttpClient("RemoteContractCloudinary", client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<PropFlow.Modules.RemoteOnlineSign.Infrastructure.Storage.IRemotePdfStorage, PropFlow.Modules.RemoteOnlineSign.Infrastructure.Storage.CloudinaryRemotePdfStorage>();
builder.Services.AddScoped<PropFlow.Modules.RemoteOnlineSign.Application.IPdfSignatureStamper, PropFlow.Modules.RemoteOnlineSign.Application.PdfSignatureStamper>();
builder.Services.AddScoped<PropFlow.Modules.RemoteOnlineSign.Application.IRemoteContractStatusNotifier, PropFlow.Modules.RemoteOnlineSign.Presentation.RemoteContractStatusNotifier>();
builder.Services.AddScoped<PropFlow.Modules.RemoteOnlineSign.Application.IRemoteContractInvitationCommitter, RemoteContractInvitationCommitter>();
builder.Services.AddHostedService<PropFlow.Modules.RemoteOnlineSign.Application.RemoteOnlineSignExpirationWorker>();

builder.Services.AddDbContext<MaintenanceDbContext>((services, options) =>
    options.AddInterceptors(services.GetRequiredService<SystemAuditInterceptor>()).UseNpgsql(
        services.GetRequiredService<NpgsqlConnection>(),
        npgsql => npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            "maintenance")));

builder.Services.AddDbContext<BillingDbContext>((services, options) =>
    options.AddInterceptors(services.GetRequiredService<SystemAuditInterceptor>()).UseNpgsql(
        services.GetRequiredService<IConfiguration>().GetConnectionString("PropFlowDatabase"),
        npgsql => npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            "billing")));

builder.Services.AddDbContext<PaymentsDbContext>((services, options) =>
    options.AddInterceptors(services.GetRequiredService<SystemAuditInterceptor>()).UseNpgsql(
        services.GetRequiredService<IConfiguration>().GetConnectionString("PropFlowDatabase"),
        npgsql => npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            "payments")));

builder.Services.AddDbContext<AiClassificationDbContext>((services, options) =>
    options.AddInterceptors(services.GetRequiredService<SystemAuditInterceptor>()).UseNpgsql(
        services.GetRequiredService<IConfiguration>().GetConnectionString("PropFlowDatabase"),
        npgsql => npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            "ai_classification")));

builder.Services.AddDbContext<AiRecommendationDbContext>((services, options) =>
    options.AddInterceptors(services.GetRequiredService<SystemAuditInterceptor>()).UseNpgsql(
        services.GetRequiredService<IConfiguration>().GetConnectionString("PropFlowDatabase"),
        npgsql => npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            "ai_recommendation")));

builder.Services.AddDbContext<CommunicationDbContext>((services, options) =>
    options.AddInterceptors(
        services.GetRequiredService<SystemAuditInterceptor>())
    .UseNpgsql(
        services.GetRequiredService<NpgsqlConnection>(),
        npgsql => npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            "communication")));

// Read scope uses the existing FE-05/FE-07 assignment data.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAssignedAssetSource, PropFlow.Modules.Maintenance.Infrastructure.MaintenanceAssignedAssetSource>();
builder.Services.AddScoped<IAssignedAssetSource, ServiceRequestAssignedAssetSource>();
builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Application.IAssetReadAccess, AssignedAssetReadAccess>();

// Register Module Services
builder.Services.AddScoped<PropFlow.Modules.Complaints.Application.IComplaintStore, PropFlow.Modules.Complaints.Infrastructure.Persistence.EfComplaintStore>();
builder.Services.AddScoped<PropFlow.Modules.Complaints.Application.IComplaintCommitter, ComplaintCommitter>();
builder.Services.AddScoped<PropFlow.Modules.Complaints.Application.IComplaintContextSource, ComplaintContextSource>();
builder.Services.AddScoped<PropFlow.Modules.Complaints.Application.ComplaintUseCases>();
builder.Services.AddScoped<PropFlow.Modules.RemoteOnlineSign.Application.RemoteContractService>();
builder.Services.AddScoped<PropFlow.Modules.RemoteOnlineSign.Application.IParkingReservationRenewal, ParkingReservationRenewal>();
builder.Services.AddScoped<PropFlow.Modules.RemoteOnlineSign.Application.IParkingReservationCancellation, ParkingReservationCancellation>();
builder.Services.AddScoped<PropFlow.Modules.RemoteOnlineSign.Application.IParkingSigningPaymentSource, ParkingSigningPaymentSource>();
builder.Services.AddScoped<PropFlow.Modules.RemoteOnlineSign.Infrastructure.Persistence.IRemoteContractCodeGenerator, PropFlow.Modules.RemoteOnlineSign.Infrastructure.Persistence.RemoteContractCodeGenerator>();
builder.Services.AddHostedService<PropFlow.Modules.RemoteOnlineSign.Application.RemoteOnlineSignSignatureCleanupWorker>();
builder.Services.AddScoped<PropFlow.Modules.Communication.Application.Announcements.IAnnouncementStore, EfAnnouncementStore>();
builder.Services.AddScoped<PropFlow.Modules.Communication.Application.Announcements.AnnouncementUseCases>();
builder.Services.AddScoped<PropFlow.Modules.Communication.Application.IComplaintClosureNotice, PropFlow.Modules.Communication.Infrastructure.ComplaintClosureNotice>();
builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Application.Buildings.Services.IBuildingService, PropFlow.Modules.PropertyAssets.Application.Buildings.Services.BuildingService>();
builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Application.IPropertyAssetsStore, PropFlow.Modules.PropertyAssets.Infrastructure.Persistence.EfPropertyAssetsStore>();
builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Application.Facilities.Services.IFacilityService, PropFlow.Modules.PropertyAssets.Application.Facilities.Services.FacilityService>();
builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Application.Equipment.Services.IEquipmentService, PropFlow.Modules.PropertyAssets.Application.Equipment.Services.EquipmentService>();
builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Contracts.IMaintenanceAssetSource, PropFlow.Modules.PropertyAssets.Infrastructure.MaintenanceAssetSource>();
builder.Services.AddScoped<ISharedFacilityCatalog, SharedFacilityCatalog>();
builder.Services.AddScoped<FacilityGuideService>();
builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Application.Parking.IParkingStore, PropFlow.Modules.PropertyAssets.Infrastructure.Parking.EfParkingStore>();
builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Application.Parking.IParkingInvoiceProgressSource, ParkingInvoiceProgressSource>();
builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Infrastructure.Parking.ParkingSales>();
    builder.Services.AddScoped<PropFlow.Api.Composition.ParkingSaleDependencies>();
    builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Application.Parking.IParkingSaleDependencies>(
        services => services.GetRequiredService<PropFlow.Api.Composition.ParkingSaleDependencies>());
    builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Application.Parking.IParkingUsageDependencies>(
        services => services.GetRequiredService<PropFlow.Api.Composition.ParkingSaleDependencies>());
builder.Services.AddScoped<PropFlow.Modules.Billing.Infrastructure.Finance.ParkingPurchaseBilling>();
builder.Services.AddHostedService<PropFlow.Api.Composition.ParkingSaleWorker>();
builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Application.Parking.ParkingWorkspace>();
builder.Services.AddSingleton<PropFlow.Modules.PropertyAssets.Infrastructure.Parking.ParkingVisionCooldown>();
builder.Services.AddHttpClient("ParkingPlanGemini", (services, client) =>
{
    var ai = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ChatAiOptions>>().Value;
    client.BaseAddress = new Uri(ai.BaseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(90); client.MaxResponseContentBufferSize = 2 * 1024 * 1024;
});
builder.Services.AddScoped<PropFlow.Modules.PropertyAssets.Application.Parking.IParkingPlanRecognition>(services =>
{
    var ai = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ChatAiOptions>>().Value;
    return new PropFlow.Modules.PropertyAssets.Infrastructure.Parking.GeminiParkingPlanRecognition(
        new PropFlow.Shared.GeminiStructuredClient(services.GetRequiredService<IHttpClientFactory>().CreateClient("ParkingPlanGemini"),
            ai.ApiKey, builder.Configuration["Parking:Ai:Model"] ?? ai.AnswerModel, ai.Enabled),
        services.GetRequiredService<ILogger<PropFlow.Modules.PropertyAssets.Infrastructure.Parking.GeminiParkingPlanRecognition>>(),
        builder.Configuration.GetSection("Parking:Ai").Get<PropFlow.Modules.PropertyAssets.Infrastructure.Parking.ParkingVisionOptions>(),
        services.GetRequiredService<PropFlow.Modules.PropertyAssets.Infrastructure.Parking.ParkingVisionCooldown>());
});
builder.Services.AddScoped<IFacilityGuideSource>(sp => sp.GetRequiredService<FacilityGuideService>());
builder.Services.AddOptions<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.FacilityRecommendationOptions>()
    .BindConfiguration("FacilityRecommendations")
    .Validate(x => x.MaxCandidates is >= 1 and <= 30 && x.AiRequestsPerUserDay > 0 && x.AiRequestsPerDay > 0 && x.CacheMinutes is >= 1 and <= 30,
        "Cấu hình gợi ý tiện ích không hợp lệ.").ValidateOnStart();
builder.Services.AddSingleton(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.FacilityRecommendationOptions>>().Value);
builder.Services.AddScoped<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.IFacilityResidentAccess, FacilityResidentAccess>();
builder.Services.AddScoped<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.IFacilityNeedAdvisor, PropFlow.Modules.AiRecommendation.Infrastructure.FacilityDiscovery.GeminiFacilityNeedAdvisor>();
builder.Services.AddScoped<PropFlow.Modules.AiRecommendation.Infrastructure.FacilityDiscovery.FacilityRecommendations>();
builder.Services.AddOptions<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.FacilitySpeechOptions>()
    .BindConfiguration("FacilityRecommendations:Speech")
    .Validate(x => System.Text.RegularExpressions.Regex.IsMatch(x.Model, "^[a-zA-Z0-9._-]{1,128}$") && x.PerResidentHour > 0 && x.PerDay > 0, "Cấu hình giọng đọc tiện ích không hợp lệ.").ValidateOnStart();
builder.Services.AddSingleton(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.FacilitySpeechOptions>>().Value);
builder.Services.AddHttpClient("FacilityGeminiSpeech", (sp, client) => {
    var configured = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<ChatAiOptions>>().Value;
    client.BaseAddress = new Uri(configured.BaseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(45); client.MaxResponseContentBufferSize = 8 * 1024 * 1024;
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.IFacilitySpeechProvider>(sp => {
    var configured = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<ChatAiOptions>>().Value;
    return new PropFlow.Modules.AiRecommendation.Infrastructure.FacilityDiscovery.GeminiFacilitySpeech(
        sp.GetRequiredService<IHttpClientFactory>().CreateClient("FacilityGeminiSpeech"), configured.ApiKey,
        sp.GetRequiredService<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.FacilitySpeechOptions>().Model, configured.Ready,
        sp.GetRequiredService<ILogger<PropFlow.Modules.AiRecommendation.Infrastructure.FacilityDiscovery.GeminiFacilitySpeech>>());
});
builder.Services.AddSingleton<PropFlow.Modules.AiRecommendation.Infrastructure.FacilityDiscovery.FacilitySpeech>();
builder.Services.AddOptions<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.FacilityLiveOptions>()
    .BindConfiguration("FacilityRecommendations:Live")
    .Validate(x => System.Text.RegularExpressions.Regex.IsMatch(x.Model, "^[a-zA-Z0-9._-]{1,100}$") &&
        x.SessionMinutes is >= 1 and <= 15 && x.MaxOutputTokens is >= 128 and <= 2048 && x.EndOfSpeechSilenceMs is >= 300 and <= 1500 &&
        (x.ThinkingBudget is null or >= 0 and <= 2048) &&
        Uri.TryCreate(x.WebSocketUrl, UriKind.Absolute, out var uri) && uri.Scheme == "wss" && uri.Host == "generativelanguage.googleapis.com" && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment) && string.IsNullOrEmpty(uri.UserInfo),
        "Cấu hình hội thoại tiện ích không hợp lệ.").ValidateOnStart();
builder.Services.AddSingleton(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.FacilityLiveOptions>>().Value);
builder.Services.AddScoped<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.IFacilityLiveProvider>(sp => {
    var configured = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<ChatAiOptions>>().Value;
    return new PropFlow.Modules.AiRecommendation.Infrastructure.FacilityDiscovery.GeminiFacilityLive(
        sp.GetRequiredService<IHttpClientFactory>().CreateClient("FacilityGeminiSpeech"), configured.ApiKey, configured.Ready,
        sp.GetRequiredService<PropFlow.Modules.AiRecommendation.Application.FacilityDiscovery.FacilityLiveOptions>(),
        sp.GetRequiredService<ILogger<PropFlow.Modules.AiRecommendation.Infrastructure.FacilityDiscovery.GeminiFacilityLive>>());
});
builder.Services.AddScoped<PropFlow.Modules.AiRecommendation.Infrastructure.FacilityDiscovery.FacilityLiveSessions>();
builder.Services.AddScoped<IMaintenanceStaffDirectory, MaintenanceStaffDirectory>();
builder.Services.AddScoped<MaintenanceService>();
builder.Services.AddScoped<IMaintenanceAssetTransactionCoordinator, MaintenanceAssetTransactionCoordinator>();
builder.Services.AddScoped<PropFlow.Modules.Maintenance.Application.IMaintenanceEvidenceStorage, CloudinaryMaintenanceEvidenceStorage>();
builder.Services.AddScoped<PropFlow.Modules.Maintenance.Application.IMaintenanceNotifier, PropFlow.Modules.Maintenance.Presentation.Hubs.MaintenanceNotifier>();
builder.Services.AddSingleton<IUserIdProvider, PropFlow.Modules.Maintenance.Presentation.Hubs.MaintenanceUserIdProvider>();
builder.Services.AddHostedService<MaintenanceScheduleActivationWorker>();
builder.Services.AddScoped<PropFlow.Modules.Apartments.Application.IApartmentStatisticsReader, PropFlow.Modules.Apartments.Infrastructure.Persistence.EfApartmentStatisticsReader>();

// Add services to the container.
builder.Services.AddSingleton<IRealtimeSessionValidation, RealtimeSessionValidation>();
builder.Services.AddSingleton<SessionConnections>();
builder.Services.AddSingleton<PropFlow.Modules.Authentication.Contracts.IAccountSessionInvalidation>(services =>
    services.GetRequiredService<SessionConnections>());
builder.Services.AddSingleton<SessionHubFilter>();
builder.Services.AddSignalR(options => options.AddFilter<SessionHubFilter>());
builder.Services.AddSingleton(typeof(HubLifetimeManager<>), typeof(SessionHubLifetimeManager<>));
builder.Services.AddHostedService<SessionConnectionReconciliation>();
builder.Services.AddControllers(options => options.Filters.Add<DirectoryChangeFilter>())
    .AddApplicationPart(typeof(PropFlow.Modules.AiChatbot.Presentation.KnowledgeDocumentsController).Assembly)
    .AddApplicationPart(typeof(PropFlow.Modules.Administration.Presentation.AdministrationController).Assembly)
    .AddApplicationPart(typeof(PropFlow.Modules.Reporting.Presentation.AdministrationOverviewController).Assembly)
    .AddApplicationPart(typeof(PropFlow.Modules.PropertyAssets.Presentation.Controllers.FacilitiesController).Assembly)
    .AddApplicationPart(typeof(PropFlow.Modules.Apartments.Presentation.ApartmentsController).Assembly)
    .AddApplicationPart(typeof(ResidentsController).Assembly)
    .AddApplicationPart(typeof(PropFlow.Modules.Complaints.Presentation.ComplaintsController).Assembly)
    .AddApplicationPart(typeof(ResidentServiceRequestsController).Assembly)
    .AddApplicationPart(typeof(MaintenanceController).Assembly)
    .AddApplicationPart(typeof(PropFlow.Modules.Billing.Presentation.BillingFinanceController).Assembly)
    .AddApplicationPart(typeof(PropFlow.Modules.Payments.Presentation.PaymentsFinanceController).Assembly)
    .AddApplicationPart(typeof(PropFlow.Modules.Communication.Presentation.ResidentNotificationsController).Assembly);
builder.Services.AddScoped<IInvoiceFinancialSource, InvoiceFinancialSource>();
builder.Services.AddScoped<IServiceRequestBilling, ServiceRequestBilling>();
builder.Services.AddScoped<IConfirmedPaymentSource, ConfirmedPaymentSource>();
builder.Services.AddScoped<BillingFinanceQueries>();
builder.Services.AddScoped<PaymentFinanceStore>();
builder.Services.AddScoped<IPaymentFinanceStore>(services => new PaymentFinanceNotifications(
    services.GetRequiredService<PaymentFinanceStore>(),
    services.GetRequiredService<IBillingCycle>(),
    services.GetRequiredService<ILogger<PaymentFinanceNotifications>>()));
builder.Services.AddScoped<PaymentFinanceUseCases>();
builder.Services.AddScoped<IPaymentDestinationStore, PaymentDestinationStore>();
builder.Services.AddScoped<IPaymentAccountProtector, PaymentAccountProtector>();
builder.Services.AddHttpClient<IPaymentBankDirectory, VietQrBankDirectory>(client =>
{
    client.BaseAddress = new Uri("https://api.vietqr.io/");
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddScoped<PaymentDestinationSettings>();
builder.Services.AddScoped<ResidentServiceRequestPayments>();
builder.Services.AddScoped<PropFlow.Modules.Payments.Contracts.IInvoicePaymentInstructions>(services => services.GetRequiredService<ResidentServiceRequestPayments>());
builder.Services.AddOptions<SePayOptions>().BindConfiguration("Payments:SePay")
    .Validate(SePayLiveConfiguration.Valid, "SePay Live cần địa chỉ webhook HTTPS công khai và khóa xác thực hợp lệ (ít nhất 32 ký tự).")
    .ValidateOnStart();
builder.Services.Configure<SePayOAuthOptions>(builder.Configuration.GetSection("Payments:SePay:OAuth"));
builder.Services.AddHttpClient<SePayOAuth>(client => client.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<OAuthSePayBankAccounts>();
builder.Services.AddHttpClient<ISePayConnectionProbe, SePayConnectionProbe>(client => client.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<SePayConnectionSettings>();
builder.Services.AddHttpClient<SePayBankAccounts>(client => client.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<ISePayBankAccounts>(sp => sp.GetRequiredService<SePayOAuth>().Enabled
    ? sp.GetRequiredService<OAuthSePayBankAccounts>() : sp.GetRequiredService<SePayBankAccounts>());
builder.Services.AddScoped<SePayAccountSelection>();
builder.Services.AddScoped<SePayWebhook>();
builder.Services.AddScoped<SePayInbox>();
builder.Services.AddScoped<BankTransferReview>();
builder.Services.AddHostedService<SePayInboxWorker>();
builder.Services.AddScoped<BillingHouseholdDirectory>();
builder.Services.AddScoped<IBillingHouseholdDirectory>(sp => sp.GetRequiredService<BillingHouseholdDirectory>());
builder.Services.AddScoped<PropFlow.Modules.Communication.Application.IFinanceEmailRecipientDirectory>(sp => sp.GetRequiredService<BillingHouseholdDirectory>());
builder.Services.AddScoped<IPaymentNoticeSource, PaymentNoticeSource>();
builder.Services.AddScoped<IBillingCycle, BillingCycle>();
builder.Services.AddScoped<IRentalPricing, RentalPricing>();
builder.Services.AddScoped<PropFlow.Modules.Communication.Application.IFinanceNotificationStore, PropFlow.Modules.Communication.Infrastructure.FinanceNoticePublisher>();
builder.Services.AddScoped<PropFlow.Modules.Communication.Application.IFinanceNotificationRealtime, PropFlow.Modules.Communication.Presentation.FinanceNotificationRealtime>();
builder.Services.AddScoped<IFinanceNoticePublisher, FinanceNoticePublisherBridge>();
builder.Services.AddScoped<IPricingChangePublisher, PricingChangePublisher>();
builder.Services.AddScoped<PricingChangeDispatcher>();
builder.Services.AddScoped<IPricingChangeDelivery>(sp => sp.GetRequiredService<PricingChangeDispatcher>());
builder.Services.AddHostedService<PricingChangeWorker>();
builder.Services.AddScoped<OperationalNoticeDispatcher>();
builder.Services.AddHostedService<OperationalNoticeWorker>();
builder.Services.Configure<PropFlow.Modules.Communication.Infrastructure.FinanceMailOptions>(builder.Configuration.GetSection("Authentication:Mail"));
builder.Services.Configure<PropFlow.Modules.Communication.Infrastructure.FinanceMailOptions>(builder.Configuration.GetSection("FinanceEmail"));
builder.Services.AddHostedService<BillingCycleWorker>();
builder.Services.AddHostedService<PropFlow.Modules.Communication.Infrastructure.FinanceEmailWorker>();
builder.Services.AddScoped<PropFlow.Modules.Communication.Application.ApartmentNotices.IApartmentNoticeStore, PropFlow.Modules.Communication.Infrastructure.ApartmentNoticeStore>();
builder.Services.AddScoped<PropFlow.Modules.Communication.Application.ApartmentNotices.ApartmentNoticeUseCases>();
builder.Services.AddScoped<PropFlow.Modules.Communication.Application.ApartmentNotices.IApartmentNoticeEmailTransport, PropFlow.Modules.Communication.Infrastructure.ApartmentNoticeSmtpTransport>();
builder.Services.AddScoped<PropFlow.Modules.Communication.Infrastructure.ApartmentNoticeEmailDispatcher>();
builder.Services.AddHostedService<PropFlow.Modules.Communication.Infrastructure.ApartmentNoticeEmailWorker>();
builder.Services.AddScoped<PropFlow.Modules.Apartments.Contracts.IApartmentNoticeSource, PropFlow.Modules.Apartments.Infrastructure.ApartmentNoticeSource>();
builder.Services.AddScoped<PropFlow.Modules.Residents.Contracts.IResidentApartmentNoticeSource, PropFlow.Modules.Residents.Infrastructure.ResidentApartmentNoticeSource>();
builder.Services.AddPropFlowAuthentication(builder.Configuration);
builder.Services.AddScoped<IResidentOnboarding, ResidentOnboarding>();
builder.Services.AddScoped<IResidentAccountScope, ResidentAccountScope>();
builder.Services.AddScoped<IResidentResidenceSource, ResidentResidenceSource>();
builder.Services.AddScoped<IServiceRequestSubmissionStore, ServiceRequestSubmissionStore>();
builder.Services.AddScoped<SubmitServiceRequestHandler>();
builder.Services.AddScoped<IResidentServiceRequestReadStore, ResidentServiceRequestReadStore>();
builder.Services.AddScoped<ListResidentServiceRequestsHandler>();
builder.Services.AddScoped<IResidentServiceRequestDetailStore, ResidentServiceRequestDetailStore>();
builder.Services.AddScoped<GetResidentServiceRequestHandler>();
builder.Services.AddScoped<IResidentServiceRequestFeedbackStore, ResidentServiceRequestFeedbackStore>();
builder.Services.AddScoped<RateResidentServiceRequestHandler>();
builder.Services.AddScoped<PropFlow.Modules.ServiceRequests.Application.AcceptResidentServiceRequest.IResidentCompletionStore, ResidentCompletionStore>();
builder.Services.AddScoped<PropFlow.Modules.ServiceRequests.Application.AcceptResidentServiceRequest.ResidentCompletionHandler>();
builder.Services.AddScoped<IServiceRequestMaintenanceSource, ServiceRequestMaintenanceSource>();
builder.Services.AddScoped<PropFlow.Modules.ServiceRequests.Application.ReviewManagerServiceRequests.IManagerServiceRequestStore, ManagerServiceRequestStore>();
builder.Services.AddScoped<PropFlow.Modules.ServiceRequests.Application.ReviewManagerServiceRequests.ManagerServiceRequestReviewHandler>();
builder.Services.AddScoped<IManagerServiceRequestInsightSource, ManagerServiceRequestInsightSource>();
builder.Services.AddScoped<IStaffServiceRequestStore, StaffServiceRequestStore>();
builder.Services.AddScoped<AdditionalCostConsentService>();
builder.Services.AddScoped<ServiceRequestCostNoticeDispatcher>();
builder.Services.AddScoped<WorkflowNotificationDelivery>();
builder.Services.AddScoped<LocalServiceRequestEvidenceStorage>();
builder.Services.AddHttpClient<CloudinaryServiceRequestEvidenceStorage>(client =>
    client.Timeout = TimeSpan.FromSeconds(90));
builder.Services.AddScoped<IServiceRequestEvidenceStorage>(services =>
    services.GetRequiredService<CloudinaryServiceRequestEvidenceStorage>());
builder.Services.AddScoped<IServiceRequestRealtimeNotifier, ServiceRequestRealtimeNotifier>();
builder.Services.AddScoped<StaffServiceRequestHandler>();
builder.Services.AddScoped<PropFlow.Modules.Residents.Application.ResidentResidencyService>();
builder.Services.AddScoped<PropFlow.Modules.Residents.Application.ResidentManagementSummaryQuery>();
builder.Services.AddScoped<PropFlow.Modules.Residents.Application.ResidentOnboardingService>();
builder.Services.AddScoped<PropFlow.Modules.Residents.Application.ResidentCodeGenerator>();
builder.Services.AddScoped<PropFlow.Modules.Residents.Application.ResidentDuplicatePolicy>();
builder.Services.AddScoped<PropFlow.Modules.Residents.Application.ResidentProfileService>();
builder.Services.AddScoped<IAccountAccess, AccountAccessService>();
builder.Services.AddScoped<IAdministrationTransaction, AdministrationTransaction>();
builder.Services.AddScoped<IInternalAccountProfileStore, InternalAccountProfileStore>();
builder.Services.AddScoped<ManageInternalAccountProfile>();
builder.Services.AddScoped<IAtomicTransactionCoordinator, AtomicTransactionCoordinator>();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(PropFlow.Modules.Authentication.Contracts.ResidentAccountPolicies.Read,
        policy => policy.RequireRole("MANAGER").RequireClaim("permission", PropFlow.Modules.Authentication.Contracts.ResidentAccountPolicies.Read));
    options.AddPolicy(PropFlow.Modules.Authentication.Contracts.ResidentAccountPolicies.RequestEmailChange,
        policy => policy.RequireRole("MANAGER").RequireClaim("permission", PropFlow.Modules.Authentication.Contracts.ResidentAccountPolicies.RequestEmailChange));
    options.AddPolicy(KnowledgePolicies.Read, policy => policy.RequireAssertion(context => KnowledgePolicies.CanRead(context.User)));
    options.AddPolicy(KnowledgePolicies.Manage, policy => policy.RequireAssertion(context => KnowledgePolicies.CanManage(context.User)));
    options.AddPolicy(ResidentChatPolicy.Use, policy => policy.RequireAssertion(context => ResidentChatPolicy.Allowed(context.User)));
    options.AddPolicy(SupportChatPolicies.Use, policy => policy.RequireAssertion(context => SupportChatPolicies.CanUse(context.User)));
    options.AddPolicy(SupportChatPolicies.Manager, policy => policy.RequireAssertion(context => SupportChatPolicies.IsManager(context.User)));
    options.AddPolicy(SupportChatPolicies.Resident, policy => policy.RequireAssertion(context => SupportChatPolicies.IsResident(context.User)));
    options.AddPolicy("finance.manage", policy => policy.RequireRole(SystemRoleCodes.Accountant).RequireClaim("permission", SystemPermissionCodes.ManageFinance));
    options.AddPolicy(PaymentSettingsAuthorizationPolicies.Manage,
        policy => policy.RequireRole(SystemRoleCodes.Admin).RequireClaim("permission", SystemPermissionCodes.ManagePaymentDestination));
    options.AddPolicy("billing.configure", policy => policy.RequireRole(SystemRoleCodes.Manager).RequireClaim("permission", SystemPermissionCodes.ManageOperations));
    options.AddPolicy("billing.read", policy => policy.RequireAssertion(c =>
        (c.User.IsInRole(SystemRoleCodes.Manager) && c.User.HasClaim("permission", SystemPermissionCodes.ManageOperations)) ||
        (c.User.IsInRole(SystemRoleCodes.Accountant) && c.User.HasClaim("permission", SystemPermissionCodes.ManageFinance))));
    options.AddPolicy(AdministrationAuthorizationPolicies.ManageInternalAccounts,
        policy => policy.RequireRole(SystemRoleCodes.Admin).RequireClaim("permission", SystemPermissionCodes.ManageInternalAccounts));
    options.AddPolicy(AdministrationAuthorizationPolicies.ManageSystemConfiguration,
        policy => policy.RequireRole(SystemRoleCodes.Admin).RequireClaim("permission", SystemPermissionCodes.ManageSystemConfiguration));
    options.AddPolicy(AdministrationAuthorizationPolicies.ViewAdministrationActivity,
        policy => policy.RequireRole(SystemRoleCodes.Admin).RequireClaim("permission", SystemPermissionCodes.ViewAdministrationActivity));
    options.AddPolicy(AdministrationAuthorizationPolicies.ViewSystemOverview,
        policy => policy.RequireRole(SystemRoleCodes.Admin).RequireClaim("permission", SystemPermissionCodes.ViewSystemOverview));
    options.AddPolicy(ServiceRequestsAuthorizationPolicies.Manage,
        policy => policy.RequireRole(SystemRoleCodes.Manager).RequireClaim("permission", SystemPermissionCodes.ManageOperations));
    options.AddPolicy(ServiceRequestsAuthorizationPolicies.WorkAssigned,
        policy => policy.RequireRole(SystemRoleCodes.Staff).RequireClaim("permission", SystemPermissionCodes.PerformAssignedOperations));
    options.AddPolicy(PropertyAssetsAuthorizationPolicies.View, policy =>
        policy.RequireAssertion(context =>
            (context.User.IsInRole(SystemRoleCodes.Manager) && context.User.HasClaim("permission", SystemPermissionCodes.ManageOperations)) ||
            (context.User.IsInRole(SystemRoleCodes.Staff) && context.User.HasClaim("permission", SystemPermissionCodes.PerformAssignedOperations))));
    options.AddPolicy(PropertyAssetsAuthorizationPolicies.Manage,
        policy => policy.RequireRole(SystemRoleCodes.Manager).RequireClaim("permission", SystemPermissionCodes.ManageOperations));
    options.AddPolicy(PropertyAssetsAuthorizationPolicies.ParkingOperations,
        policy => policy.RequireRole(SystemRoleCodes.Staff).RequireClaim("permission", SystemPermissionCodes.PerformAssignedOperations));
    options.AddPolicy(MaintenanceAuthorizationPolicies.Manage,
        policy => policy.RequireRole(SystemRoleCodes.Manager).RequireClaim("permission", SystemPermissionCodes.ManageOperations));
    options.AddPolicy(MaintenanceAuthorizationPolicies.View, policy => policy.RequireAssertion(context =>
        (context.User.IsInRole(SystemRoleCodes.Manager) && context.User.HasClaim("permission", SystemPermissionCodes.ManageOperations)) ||
        (context.User.IsInRole(SystemRoleCodes.Staff) && context.User.HasClaim("permission", SystemPermissionCodes.PerformAssignedOperations))));
    options.AddPolicy(MaintenanceAuthorizationPolicies.Work,
        policy => policy.RequireRole(SystemRoleCodes.Staff).RequireClaim("permission", SystemPermissionCodes.PerformAssignedOperations));
    options.AddPolicy(ResidentsAuthorizationPolicies.Manage,
        policy => policy.RequireRole(SystemRoleCodes.Manager).RequireClaim("permission", SystemPermissionCodes.ManageOperations));
    options.AddPolicy(PropFlow.Modules.Apartments.Presentation.ApartmentsAuthorizationPolicies.Manage, policy => policy.RequireRole(SystemRoleCodes.Manager).RequireClaim("permission", SystemPermissionCodes.ManageOperations));
    options.AddPolicy(PropFlow.Modules.Apartments.Presentation.ApartmentsAuthorizationPolicies.Read, policy => policy.RequireAssertion(context =>
        (context.User.IsInRole(SystemRoleCodes.Manager) && context.User.HasClaim("permission", SystemPermissionCodes.ManageOperations)) ||
        (context.User.IsInRole(SystemRoleCodes.Staff) && context.User.HasClaim("permission", SystemPermissionCodes.PerformAssignedOperations)) ||
        (context.User.IsInRole(SystemRoleCodes.Accountant) && context.User.HasClaim("permission", SystemPermissionCodes.ManageFinance))));
    options.AddPolicy(ResidentsAuthorizationPolicies.Read, policy => policy.RequireAssertion(context =>
        (context.User.IsInRole(SystemRoleCodes.Manager) && context.User.HasClaim("permission", SystemPermissionCodes.ManageOperations)) ||
        (context.User.IsInRole(SystemRoleCodes.Staff) && context.User.HasClaim("permission", SystemPermissionCodes.PerformAssignedOperations)) ||
        (context.User.IsInRole(SystemRoleCodes.Accountant) && context.User.HasClaim("permission", SystemPermissionCodes.ManageFinance))));
    options.AddPolicy(ServiceRequestsAuthorizationPolicies.SubmitAsResident,
        policy => policy.RequireRole(SystemRoleCodes.Resident));
    options.AddPolicy("complaints.manage", policy => policy.RequireAuthenticatedUser().RequireRole(SystemRoleCodes.Manager)
        .RequireClaim("permission", SystemPermissionCodes.ManageOperations));
    options.AddPolicy("announcements.publish", policy => policy.RequireAuthenticatedUser().RequireRole(SystemRoleCodes.Manager)
        .RequireClaim("permission", SystemPermissionCodes.ManageOperations));
    options.AddPolicy("complaints.work", policy => policy.RequireAuthenticatedUser().RequireRole(SystemRoleCodes.Staff)
        .RequireClaim("permission", SystemPermissionCodes.PerformAssignedOperations));
    options.AddPolicy("complaints.access", policy => policy.RequireAuthenticatedUser().RequireAssertion(c =>
        Guid.TryParse(c.User.FindFirst("sub")?.Value, out var actor) && actor != Guid.Empty &&
        (c.User.IsInRole(SystemRoleCodes.Resident) ||
         c.User.IsInRole(SystemRoleCodes.Manager) && c.User.HasClaim("permission", SystemPermissionCodes.ManageOperations) ||
         c.User.IsInRole(SystemRoleCodes.Staff) && c.User.HasClaim("permission", SystemPermissionCodes.PerformAssignedOperations))));
    options.AddPolicy("announcements.access", policy => policy.RequireAuthenticatedUser().RequireAssertion(c =>
        Guid.TryParse(c.User.FindFirst("sub")?.Value, out var actor) && actor != Guid.Empty &&
        (c.User.IsInRole(SystemRoleCodes.Resident) ||
         c.User.IsInRole(SystemRoleCodes.Manager) && c.User.HasClaim("permission", SystemPermissionCodes.ManageOperations))));
});
builder.Services.AddScoped<IApartmentOverviewSource, ApartmentOverviewSource>();
builder.Services.AddScoped<IApartmentResidentRelationshipSource, ApartmentResidentRelationshipSource>();
builder.Services.AddScoped<IApartmentOwnershipCommand, PropFlow.Modules.Apartments.Application.ApartmentOwnershipCommand>();
builder.Services.AddScoped<PropFlow.Modules.Apartments.Application.IApartmentStatusCommand, PropFlow.Modules.Apartments.Application.ApartmentStatusCommand>();
builder.Services.AddScoped<PropFlow.Modules.Apartments.Application.ApartmentUnitTypeService>();
builder.Services.AddScoped<IResidentApartmentReadSource, ResidentApartmentReadSource>();
builder.Services.AddScoped<ICurrentBuildingTimeZone, CurrentBuildingTimeZone>();
builder.Services.AddScoped<ICurrentBuildingFloorLimit, CurrentBuildingFloorLimit>();
builder.Services.AddScoped<IResidentOverviewSource, ResidentOverviewSource>();
builder.Services.AddScoped<IServiceRequestOverviewSource, ServiceRequestOverviewSource>();
builder.Services.AddScoped<AdministrationOverviewQuery>();
builder.Services.AddExceptionHandler<AuthExceptionHandler>();
// AuthExceptionHandler logs safe metadata; avoid framework logging raw exception details twice.
builder.Logging.AddFilter("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", LogLevel.None);
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("parking-recognition", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst("sub")?.Value ?? "anonymous", _ => new FixedWindowRateLimiterOptions {
            PermitLimit = Math.Clamp(builder.Configuration.GetValue("Parking:Ai:RequestsPerTenMinutes", 4), 1, 30),
            Window = TimeSpan.FromMinutes(10), QueueLimit = 0 }));
    options.AddPolicy(SupportChatPolicies.RateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst("sub")?.Value ?? "anonymous", _ => new FixedWindowRateLimiterOptions {
            PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy(SupportChatPolicies.ReceiptRateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst("sub")?.Value ?? "anonymous", _ => new FixedWindowRateLimiterOptions {
            PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy(ResidentChatPolicy.RateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst("sub")?.Value ?? "anonymous", _ => new FixedWindowRateLimiterOptions {
            PermitLimit = Math.Clamp(builder.Configuration.GetValue("AiChatbot:QuestionsPerMinute", 10), 1, 100),
            Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy(PropFlow.Api.Controllers.ManagerServiceRequestClassificationController.AnalyzeRateLimit, context =>
        RateLimitPartition.GetFixedWindowLimiter(context.User.FindFirst("sub")?.Value ?? "anonymous", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = Math.Clamp(builder.Configuration.GetValue("AiClassification:RequestsPerMinute", 5), 1, 30),
            Window = TimeSpan.FromMinutes(1), QueueLimit = 0
        }));
    options.RejectionStatusCode = 429;
    options.OnRejected = async (context, ct) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
            context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(retry.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await Results.Problem(statusCode: 429, title: "Bạn gửi yêu cầu quá nhanh. Vui lòng thử lại sau.", extensions: new Dictionary<string, object?> { ["code"] = "rate_limited" }).ExecuteAsync(context.HttpContext);
    };
    foreach (var (name, count, minutes) in new[] { ("auth-login", 10, 1), ("auth-entry", 5, 15), ("auth-session", 60, 1) })
    {
        var limit = builder.Configuration.GetValue($"Authentication:RateLimits:{name}:PermitLimit", count);
        var window = builder.Configuration.GetValue($"Authentication:RateLimits:{name}:WindowMinutes", minutes);
        options.AddPolicy(name, context => RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(window), QueueLimit = 0 }));
    }
    foreach (var (name, count, minutes) in new[]
    {
        (PaymentSettingsRateLimitPolicies.Read, 120, 1),
        (PaymentSettingsRateLimitPolicies.Provider, 20, 1),
        (PaymentSettingsRateLimitPolicies.Otp, 5, 15)
    })
    {
        var limit = builder.Configuration.GetValue($"Payments:RateLimits:{name}:PermitLimit", count);
        var window = builder.Configuration.GetValue($"Payments:RateLimits:{name}:WindowMinutes", minutes);
        options.AddPolicy(name, context => RateLimitPartition.GetFixedWindowLimiter(
            context.User.FindFirst("sub")?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(window), QueueLimit = 0 }));
    }
    var residentSubmitLimit = builder.Configuration.GetValue("ServiceRequests:RateLimits:Submit:PermitLimit", 5);
    options.AddPolicy("emergency-call-start", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst("sub")?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 6, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("resident-service-request-draft-check", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst("sub")?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue("AiClassification:DraftChecksPerMinute", 5),
            Window = TimeSpan.FromMinutes(1), QueueLimit = 0
        }));
    var residentSubmitWindow = builder.Configuration.GetValue("ServiceRequests:RateLimits:Submit:WindowMinutes", 1);
    options.AddPolicy("resident-service-request-submit", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.FindFirst("sub")?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = residentSubmitLimit,
                Window = TimeSpan.FromMinutes(residentSubmitWindow),
                QueueLimit = 0
            }));
});
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options => options.CustomSchemaIds(type => type.FullName?.Replace('+', '.') ?? type.Name));

// Configure CORS for PropFlow Web host origins
builder.Services.AddCors(options =>
{
    options.AddPolicy("PropFlowWebCors", policy =>
    {
        var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .WithExposedHeaders("Content-Disposition")
                  .AllowCredentials();
        }
    });
});

var app = builder.Build();
if (knownProxyAddresses.Length > 0) app.UseForwardedHeaders();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseMiddleware<SystemActivityMiddleware>();
app.UseExceptionHandler();

app.UseCors("PropFlowWebCors");

app.UseMiddleware<AuthSecurityEvents>();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHub<PropFlow.Modules.Maintenance.Presentation.Hubs.MaintenanceHub>("/hubs/maintenance", options => options.CloseOnAuthenticationExpiration = true);
app.MapHub<PropFlow.Modules.ServiceRequests.Presentation.Hubs.ServiceRequestHub>("/hubs/service-requests", options => options.CloseOnAuthenticationExpiration = true);
app.MapHub<PropFlow.Modules.RemoteOnlineSign.Presentation.RemoteOnlineSignHub>("/hubs/remote-online-sign", options => options.CloseOnAuthenticationExpiration = true);
app.MapHub<PropFlow.Modules.Communication.Presentation.AnnouncementHub>("/hubs/announcements", options => options.CloseOnAuthenticationExpiration = true);
app.MapHub<PropFlow.Modules.Communication.Presentation.ResidentNotificationHub>("/hubs/resident-notifications", options => options.CloseOnAuthenticationExpiration = true)
    .RequireAuthorization(policy => policy.RequireRole(SystemRoleCodes.Resident));
app.MapHub<PropFlow.Modules.Communication.Presentation.ResidentNotificationHub>("/hubs/notifications", options => options.CloseOnAuthenticationExpiration = true);
app.MapHub<SupportChatHub>("/hubs/support-chat", options => options.CloseOnAuthenticationExpiration = true);
app.MapHub<DirectoryHub>("/hubs/directories", options => options.CloseOnAuthenticationExpiration = true);
app.MapHub<EmergencyCallHub>("/hubs/emergency-calls", options => options.CloseOnAuthenticationExpiration = true);

app.Run();

public partial class Program { }

public sealed class DatabaseConnectionOptions
{
    public string PropFlowDatabase { get; set; } = "";
}
