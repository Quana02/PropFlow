using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using PropFlow.Testing;
using PropFlow.Modules.PropertyAssets.Infrastructure.Persistence;
using PropFlow.Modules.Billing.Infrastructure.Persistence;
using PropFlow.Modules.Communication.Infrastructure.Persistence;
using PropFlow.Modules.RemoteOnlineSign.Infrastructure.Persistence;
using System.Text.Json;

var output=Path.GetFullPath(args.FirstOrDefault()??"artifacts/ci-release");Directory.CreateDirectory(output);
var contexts=new (string Schema,string Prior,Type Type)[]{
 ("property_assets","20261126093608_AddParkingSpaceListing",typeof(PropertyAssetsDbContext)),
 ("billing","20261126102704_AddServiceRequestInvoiceRounds",typeof(BillingDbContext)),
 ("communication","20261112082535_AddEmergencyVoiceCalls",typeof(CommunicationDbContext)),
 ("remote_online_sign","20261125083309_AddAnnualContractCodeAndMetadata",typeof(RemoteOnlineSignDbContext))};
DbContext Make(string connection,string schema)=>schema switch{
 "property_assets"=>new PropertyAssetsDbContext(new DbContextOptionsBuilder<PropertyAssetsDbContext>().UseNpgsql(connection,x=>x.MigrationsHistoryTable("__EFMigrationsHistory",schema)).Options),
 "billing"=>new BillingDbContext(new DbContextOptionsBuilder<BillingDbContext>().UseNpgsql(connection,x=>x.MigrationsHistoryTable("__EFMigrationsHistory",schema)).Options),
 "communication"=>new CommunicationDbContext(new DbContextOptionsBuilder<CommunicationDbContext>().UseNpgsql(connection,x=>x.MigrationsHistoryTable("__EFMigrationsHistory",schema)).Options),
 _=>new RemoteOnlineSignDbContext(new DbContextOptionsBuilder<RemoteOnlineSignDbContext>().UseNpgsql(connection,x=>x.MigrationsHistoryTable("__EFMigrationsHistory",schema)).Options)};
var script="";var metadata=new List<object>();
foreach(var item in contexts){await using var db=Make("Host=127.0.0.1;Database=script_only;Username=unused",item.Schema);var ids=db.Database.GetMigrations().ToArray();script+=db.GetService<IMigrator>().GenerateScript(item.Prior,null,MigrationsSqlGenerationOptions.Idempotent|MigrationsSqlGenerationOptions.NoTransactions)+"\n";metadata.Add(new{schema=item.Schema,prior=item.Prior,current=ids.Last()});}
await File.WriteAllTextAsync(Path.Combine(output,"upgrade.sql"),script);
await File.WriteAllTextAsync(Path.Combine(output,"migrations.json"),JsonSerializer.Serialize(metadata));
if(!args.Contains("--verify")){Console.WriteLine("SQL_GENERATED_NO_DATABASE_CONNECTION");return;}
var target=TestDatabaseSafety.Dedicated();var name="propflow_release_verify_"+Guid.NewGuid().ToString("N");
await using var admin=new NpgsqlConnection(new NpgsqlConnectionStringBuilder(target.ConnectionString){Database="postgres",Pooling=false}.ConnectionString);await admin.OpenAsync();await TestDatabaseSafety.CreateAsync(admin,name);
try{
 target.Database=name;target.Pooling=false;
 foreach(var item in contexts){await using var db=Make(target.ConnectionString,item.Schema);await db.GetService<IMigrator>().MigrateAsync(item.Prior);}
 await using var connection=new NpgsqlConnection(target.ConnectionString);await connection.OpenAsync();
 async Task<object?> Query(string sql){await using var command=new NpgsqlCommand(sql,connection){CommandTimeout=120};return await command.ExecuteScalarAsync();}
 await Query("CREATE TABLE public.release_protected_probe(id int PRIMARY KEY,value text);INSERT INTO public.release_protected_probe VALUES(1,'Synthetic preserved row');");
 await Query("INSERT INTO property_assets.parking_areas(id,name,version,draft_json,updated_at,updated_by) VALUES ('00000000-0000-0000-0000-000000000001','Synthetic',gen_random_uuid(),'{}',now(),gen_random_uuid());INSERT INTO property_assets.parking_spaces(id,area_id,status,archived,listing_status,price_vnd) SELECT gen_random_uuid(),'00000000-0000-0000-0000-000000000001',s,false,'AVAILABLE',1000000 FROM unnest(ARRAY['AVAILABLE','IN_USE','MAINTENANCE']) s;");
 await Query("INSERT INTO communication.emergency_calls(\"Id\",\"ClientRequestId\",\"ResidentUserId\",\"ResidentId\",\"ResidentName\",\"ManagerUserId\",\"ManagerConnectionId\",\"Status\",\"Revision\",\"ResidentMediaConnected\",\"ManagerMediaConnected\",\"CreatedAt\",\"UpdatedAt\") VALUES (gen_random_uuid(),gen_random_uuid(),gen_random_uuid(),gen_random_uuid(),'Synthetic resident',gen_random_uuid(),'fixture-manager','CONNECTING',4,true,true,now(),now());");
 var oldSpaces=await Query("SELECT md5(jsonb_agg(to_jsonb(t) ORDER BY id)::text) FROM property_assets.parking_spaces t;");
 for(var repeat=0;repeat<2;repeat++){await using var tx=await connection.BeginTransactionAsync();await using var command=new NpgsqlCommand(script,connection,tx){CommandTimeout=120};await command.ExecuteNonQueryAsync();await tx.CommitAsync();}
 if(!Equals(oldSpaces,await Query("SELECT md5(jsonb_agg(to_jsonb(t)-'is_for_sale' ORDER BY id)::text) FROM property_assets.parking_spaces t;")))throw new Exception("Old parking rows changed");
 if((long)(await Query("SELECT count(*) FROM communication.emergency_calls WHERE \"Status\"='RINGING' AND \"Revision\"=5 AND NOT \"ResidentMediaConnected\" AND NOT \"ManagerMediaConnected\";"))! !=1)throw new Exception("Emergency state conversion invalid");
 if((string?)await Query("SELECT value FROM public.release_protected_probe WHERE id=1")!="Synthetic preserved row")throw new Exception("Protected row changed");
 foreach(var item in contexts){await using var db=Make(target.ConnectionString,item.Schema);if((await db.Database.GetPendingMigrationsAsync()).Any())throw new Exception("Pending migration "+item.Schema);}
 Console.WriteLine("PASS_POSTGRES_FOUR_CONTEXT_UPGRADE_TWICE_PARKING_PRESERVED_EMERGENCY_CONVERSION_VERIFIED");
}finally{NpgsqlConnection.ClearAllPools();await TestDatabaseSafety.DropAsync(admin,name);Console.WriteLine("OWNED_RELEASE_FIXTURE_DROPPED");}
