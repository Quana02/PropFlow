using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using PropFlow.Testing;
using PropFlow.Modules.PropertyAssets.Infrastructure.Persistence;
using PropFlow.Modules.Billing.Infrastructure.Persistence;
using PropFlow.Modules.Communication.Infrastructure.Persistence;
using PropFlow.Modules.RemoteOnlineSign.Infrastructure.Persistence;
using PropFlow.Modules.AiChatbot.Infrastructure.Persistence;
using System.Text.Json;
using PropFlow.Modules.Authentication.Infrastructure.Persistence;
using PropFlow.Modules.Apartments.Infrastructure.Persistence;
using PropFlow.Modules.Residents.Infrastructure.Persistence;
using PropFlow.Modules.Administration.Infrastructure.Persistence;

var output=Path.GetFullPath(args.FirstOrDefault()??"artifacts/ci-release");Directory.CreateDirectory(output);
var contexts=new (string Schema,string Prior,Type Type)[]{
 ("auth","20261115110000_BindAccessTokensToSessions",typeof(AuthenticationDbContext)),
 ("property_assets","20261126093608_AddParkingSpaceListing",typeof(PropertyAssetsDbContext)),
 ("billing","20261126102704_AddServiceRequestInvoiceRounds",typeof(BillingDbContext)),
 ("communication","20261112082535_AddEmergencyVoiceCalls",typeof(CommunicationDbContext)),
 ("remote_online_sign","20261125083309_AddAnnualContractCodeAndMetadata",typeof(RemoteOnlineSignDbContext)),
 ("ai_chatbot","20261105074813_AddResidentChatKnowledgeChunks",typeof(AiChatbotDbContext))};
DbContext Make(string connection,string schema)=>schema switch{
 "auth"=>new AuthenticationDbContext(new DbContextOptionsBuilder<AuthenticationDbContext>().UseNpgsql(connection,x=>x.MigrationsHistoryTable("__EFMigrationsHistory",schema)).Options),
 "property_assets"=>new PropertyAssetsDbContext(new DbContextOptionsBuilder<PropertyAssetsDbContext>().UseNpgsql(connection,x=>x.MigrationsHistoryTable("__EFMigrationsHistory",schema)).Options),
 "billing"=>new BillingDbContext(new DbContextOptionsBuilder<BillingDbContext>().UseNpgsql(connection,x=>x.MigrationsHistoryTable("__EFMigrationsHistory",schema)).Options),
 "communication"=>new CommunicationDbContext(new DbContextOptionsBuilder<CommunicationDbContext>().UseNpgsql(connection,x=>x.MigrationsHistoryTable("__EFMigrationsHistory",schema)).Options),
 "remote_online_sign"=>new RemoteOnlineSignDbContext(new DbContextOptionsBuilder<RemoteOnlineSignDbContext>().UseNpgsql(connection,x=>x.MigrationsHistoryTable("__EFMigrationsHistory",schema)).Options),
 "ai_chatbot"=>new AiChatbotDbContext(new DbContextOptionsBuilder<AiChatbotDbContext>().UseNpgsql(connection,x=>x.MigrationsHistoryTable("__EFMigrationsHistory",schema)).Options),
 _=>throw new InvalidOperationException("Unsupported release schema")};
var script="";var metadata=new List<object>();
foreach(var item in contexts){await using var db=Make("Host=127.0.0.1;Database=script_only;Username=unused",item.Schema);var ids=db.Database.GetMigrations().ToArray();script+=db.GetService<IMigrator>().GenerateScript(item.Prior,null,MigrationsSqlGenerationOptions.Idempotent|MigrationsSqlGenerationOptions.NoTransactions)+"\n";metadata.Add(new{schema=item.Schema,prior=item.Prior,current=ids.Last(),supportedBaselines=ids.SkipWhile(id=>id!=item.Prior).ToArray()});}
await File.WriteAllTextAsync(Path.Combine(output,"upgrade.sql"),script);
await File.WriteAllTextAsync(Path.Combine(output,"migrations.json"),JsonSerializer.Serialize(metadata));
if(!args.Contains("--verify")){Console.WriteLine("SQL_GENERATED_NO_DATABASE_CONNECTION");return;}
var target=TestDatabaseSafety.Dedicated();var name="propflow_release_verify_"+Guid.NewGuid().ToString("N");
await using var admin=new NpgsqlConnection(new NpgsqlConnectionStringBuilder(target.ConnectionString){Database="postgres",Pooling=false}.ConnectionString);await admin.OpenAsync();await TestDatabaseSafety.CreateAsync(admin,name);
try{
 target.Database=name;target.Pooling=false;
 // Recreate the real cross-module baseline before Auth's integrity migrations.
 await using(var auth=Make(target.ConnectionString,"auth"))await auth.GetService<IMigrator>().MigrateAsync("20260914101250_CorrectAuthenticationEmailOtpVerification");
 await using(var property=Make(target.ConnectionString,"property_assets"))await property.GetService<IMigrator>().MigrateAsync(contexts.Single(x=>x.Schema=="property_assets").Prior);
 await using(var apartments=new ApartmentsDbContext(new DbContextOptionsBuilder<ApartmentsDbContext>().UseNpgsql(target.ConnectionString,x=>x.MigrationsHistoryTable("__EFMigrationsHistory","apartments")).Options))await apartments.Database.MigrateAsync();
 await using(var residents=new ResidentsDbContext(new DbContextOptionsBuilder<ResidentsDbContext>().UseNpgsql(target.ConnectionString,x=>x.MigrationsHistoryTable("__EFMigrationsHistory","residents")).Options))await residents.GetService<IMigrator>().MigrateAsync("20260914063807_InitialResidents");
 await using(var administration=new AdministrationDbContext(new DbContextOptionsBuilder<AdministrationDbContext>().UseNpgsql(target.ConnectionString,x=>x.MigrationsHistoryTable("__EFMigrationsHistory","administration")).Options))await administration.Database.MigrateAsync();
 foreach(var item in contexts){await using var db=Make(target.ConnectionString,item.Schema);await db.GetService<IMigrator>().MigrateAsync(item.Prior);}
 await using var connection=new NpgsqlConnection(target.ConnectionString);await connection.OpenAsync();
 async Task<object?> Query(string sql){await using var command=new NpgsqlCommand(sql,connection){CommandTimeout=120};return await command.ExecuteScalarAsync();}
 await using(var auth=(AuthenticationDbContext)Make(target.ConnectionString,"auth")){
   auth.UserAccounts.Add(new PropFlow.Modules.Authentication.Domain.Users.UserAccount("release_fixture","fixture-only-hash","Synthetic retained account",DateTimeOffset.UtcNow,email:"old@example.invalid",status:PropFlow.Modules.Authentication.Domain.Users.AccountStatus.ACTIVE,emailVerified:true));
   await auth.SaveChangesAsync();
 }
 await Query("INSERT INTO auth.privileged_action_challenges(id,user_id,purpose,payload_hash,code_hash,attempt_count,expires_at,created_at) SELECT gen_random_uuid(),id,'REMOTE_ONLINE_SIGN',repeat('A',64),'fixture-only-otp-hash',1,now()+interval '5 minutes',now() FROM auth.users WHERE username='release_fixture';");
 await Query("CREATE TABLE public.release_protected_probe(id int PRIMARY KEY,value text);INSERT INTO public.release_protected_probe VALUES(1,'Synthetic preserved row');");
 await Query("INSERT INTO ai_chatbot.knowledge_documents(\"Id\",\"LatestRevision\",\"PublishedRevision\",\"Token\",\"UpdatedAt\") VALUES ('00000000-0000-0000-0000-000000000002',1,1,gen_random_uuid(),now());INSERT INTO ai_chatbot.knowledge_revisions(\"DocumentId\",\"Number\",\"Title\",\"Content\",\"Audience\",\"CreatedBy\",\"CreatedAt\") VALUES ('00000000-0000-0000-0000-000000000002',1,'Nội quy mẫu','Nội dung đã xuất bản','RESIDENT',gen_random_uuid(),now());");
 var oldKnowledge=await Query("SELECT md5(jsonb_agg(to_jsonb(t) ORDER BY \"DocumentId\",\"Number\")::text) FROM ai_chatbot.knowledge_revisions t;");
 await Query("INSERT INTO property_assets.parking_areas(id,name,version,draft_json,updated_at,updated_by) VALUES ('00000000-0000-0000-0000-000000000001','Synthetic',gen_random_uuid(),'{}',now(),gen_random_uuid());INSERT INTO property_assets.parking_spaces(id,area_id,status,archived,listing_status,price_vnd) SELECT gen_random_uuid(),'00000000-0000-0000-0000-000000000001',s,false,'AVAILABLE',1000000 FROM unnest(ARRAY['AVAILABLE','IN_USE','MAINTENANCE']) s;");
 await Query("INSERT INTO communication.emergency_calls(\"Id\",\"ClientRequestId\",\"ResidentUserId\",\"ResidentId\",\"ResidentName\",\"ManagerUserId\",\"ManagerConnectionId\",\"Status\",\"Revision\",\"ResidentMediaConnected\",\"ManagerMediaConnected\",\"CreatedAt\",\"UpdatedAt\") VALUES (gen_random_uuid(),gen_random_uuid(),gen_random_uuid(),gen_random_uuid(),'Synthetic resident',gen_random_uuid(),'fixture-manager','CONNECTING',4,true,true,now(),now());");
 var oldSpaces=await Query("SELECT md5(jsonb_agg(to_jsonb(t) ORDER BY id)::text) FROM property_assets.parking_spaces t;");
 var oldAuth=await Query("SELECT md5(coalesce(jsonb_agg(to_jsonb(t) ORDER BY id)::text,'[]')) FROM auth.users t;");
 var oldChallenges=await Query("SELECT md5(coalesce(jsonb_agg(to_jsonb(t) ORDER BY id)::text,'[]')) FROM auth.privileged_action_challenges t;");
 await Query("INSERT INTO communication.support_conversations(\"Id\",\"ResidentUserId\",\"ResidentId\",\"ResidentName\",\"ManagerUserId\",\"ManagerName\",\"Status\",\"LastSequence\",\"CreatedAt\",\"UpdatedAt\") VALUES ('00000000-0000-0000-0000-000000000010',gen_random_uuid(),gen_random_uuid(),'Synthetic chat resident','00000000-0000-0000-0000-000000000011','Synthetic chat manager','ACTIVE',0,now(),now());");
 var oldSupport=await Query("SELECT md5(jsonb_agg(to_jsonb(t) ORDER BY \"Id\")::text) FROM communication.support_conversations t;");
 for(var repeat=0;repeat<2;repeat++){await using var tx=await connection.BeginTransactionAsync();await using var command=new NpgsqlCommand(script,connection,tx){CommandTimeout=120};await command.ExecuteNonQueryAsync();await tx.CommitAsync();}
 if(!Equals(oldSpaces,await Query("SELECT md5(jsonb_agg(to_jsonb(t)-'is_for_sale'-'usage_months'-'terms'-'deposit_vnd' ORDER BY id)::text) FROM property_assets.parking_spaces t;")))throw new Exception("Old parking rows changed");
 if(!Equals(oldAuth,await Query("SELECT md5(coalesce(jsonb_agg(to_jsonb(t) ORDER BY id)::text,'[]')) FROM auth.users t;")) || !Equals(oldChallenges,await Query("SELECT md5(coalesce(jsonb_agg(to_jsonb(t)-'target_email'-'profile_email' ORDER BY id)::text,'[]')) FROM auth.privileged_action_challenges t;")))throw new Exception("Old authentication rows changed");
 if((long)(await Query("SELECT count(*) FROM auth.email_change_notice_outbox;"))! !=0)throw new Exception("Migration queued unexpected mail");
 if((long)(await Query("SELECT count(*) FROM communication.apartment_notices;"))! !=0 ||
    (long)(await Query("SELECT count(*) FROM communication.apartment_notice_recipients;"))! !=0)throw new Exception("Migration created unexpected apartment notices or email jobs");
 if((long)(await Query("SELECT count(*) FROM communication.emergency_calls WHERE \"Status\"='RINGING' AND \"Revision\"=5 AND NOT \"ResidentMediaConnected\" AND NOT \"ManagerMediaConnected\";"))! !=1)throw new Exception("Emergency state conversion invalid");
 if((string?)await Query("SELECT value FROM public.release_protected_probe WHERE id=1")!="Synthetic preserved row")throw new Exception("Protected row changed");
 if(!Equals(oldSupport,await Query("SELECT md5(jsonb_agg(to_jsonb(t) ORDER BY \"Id\")::text) FROM communication.support_conversations t;")))throw new Exception("Existing support conversation changed");
 await Query("INSERT INTO communication.support_conversations(\"Id\",\"ResidentUserId\",\"ResidentId\",\"ResidentName\",\"ManagerUserId\",\"ManagerName\",\"Status\",\"LastSequence\",\"CreatedAt\",\"UpdatedAt\") VALUES (gen_random_uuid(),gen_random_uuid(),gen_random_uuid(),'Second synthetic resident','00000000-0000-0000-0000-000000000011','Synthetic chat manager','ACTIVE',0,now(),now());");
 if((long)(await Query("SELECT count(*) FROM communication.support_conversations WHERE \"ManagerUserId\"='00000000-0000-0000-0000-000000000011' AND \"Status\"='ACTIVE';"))! !=2)throw new Exception("Concurrent manager support migration invalid");
 if(!Equals(oldKnowledge,await Query("SELECT md5(jsonb_agg(to_jsonb(t)-'EditorState' ORDER BY \"DocumentId\",\"Number\")::text) FROM ai_chatbot.knowledge_revisions t;")) ||
    (long)(await Query("SELECT count(*) FROM ai_chatbot.knowledge_revisions WHERE \"EditorState\" IS NOT NULL;"))! != 0)throw new Exception("Legacy knowledge revisions changed");
 foreach(var item in contexts){await using var db=Make(target.ConnectionString,item.Schema);if((await db.Database.GetPendingMigrationsAsync()).Any())throw new Exception("Pending migration "+item.Schema);}
 Console.WriteLine("PASS_POSTGRES_SIX_CONTEXT_UPGRADE_TWICE_AUTH_PARKING_KNOWLEDGE_PRESERVED_NO_MAIL_QUEUED_EMERGENCY_CONVERSION_VERIFIED");
}finally{NpgsqlConnection.ClearAllPools();await TestDatabaseSafety.DropAsync(admin,name);Console.WriteLine("OWNED_RELEASE_FIXTURE_DROPPED");}
