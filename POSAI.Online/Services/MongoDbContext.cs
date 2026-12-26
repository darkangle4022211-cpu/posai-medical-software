using System;
using System.Text;
using System.Threading.Tasks;
using MongoDB.Driver;
using POSAI.Core.Domain;
using POSAI.Online.Models;

namespace POSAI.Online.Services;

public class MongoDbContext
{
    private readonly MongoClient _client;
    private readonly IMongoDatabase _centralDatabase;
    private IMongoDatabase _tenantDatabase;

    public MongoDbContext(string connectionString, string databaseName)
    {
        try
        {
            // Direct seed connection string bypassing DnsClient SRV parser issues on local routers
            var directConnStr = "mongodb://hamzazafar4022211_db_user:741dRpnNSPKbmAtC@ac-xba4rlm-shard-00-00.ldzx3bu.mongodb.net:27017,ac-xba4rlm-shard-00-01.ldzx3bu.mongodb.net:27017,ac-xba4rlm-shard-00-02.ldzx3bu.mongodb.net:27017/" + databaseName + "?ssl=true&authSource=admin&retryWrites=true&w=majority";
            var settings = MongoClientSettings.FromConnectionString(directConnStr);
            settings.ConnectTimeout = TimeSpan.FromSeconds(10);
            settings.ServerSelectionTimeout = TimeSpan.FromSeconds(10);
            _client = new MongoClient(settings);
        }
        catch
        {
            _client = new MongoClient(connectionString);
        }

        _centralDatabase = _client.GetDatabase(databaseName);
        _tenantDatabase = _centralDatabase;
        InitIndexes();
    }

    /// <summary>
    /// Central master database storing user authentications.
    /// </summary>
    public IMongoDatabase CentralDatabase => _centralDatabase;

    /// <summary>
    /// Central Users collection for user management and authentication.
    /// </summary>
    public IMongoCollection<UserDoc> Users => _centralDatabase.GetCollection<UserDoc>("Users");

    /// <summary>
    /// Active database for operational pharmacy data (isolated per manager).
    /// </summary>
    public IMongoDatabase Database => _tenantDatabase ?? _centralDatabase;

    /// <summary>
    /// Switches the active operational database to the isolated database of the current manager.
    /// - SuperAdmin => posai_cloud_db (central database)
    /// - Manager    => posai_cloud_db_mgr_<clean_manager_username>
    /// - Employee   => posai_cloud_db_mgr_<clean_creator_manager_username>
    /// </summary>
    public void SetCurrentSessionUser(User? user)
    {
        if (user == null || user.UserRole.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase))
        {
            _tenantDatabase = _centralDatabase;
            return;
        }

        string managerName;
        if (user.UserRole.Equals("Manager", StringComparison.OrdinalIgnoreCase))
        {
            managerName = user.Username;
        }
        else if (user.UserRole.Equals("Employee", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(user.CreatedBy))
        {
            managerName = user.CreatedBy;
        }
        else
        {
            managerName = user.Username;
        }

        string cleanManagerName = CleanDatabaseName(managerName);
        string dbName = $"posai_cloud_db_mgr_{cleanManagerName}";

        _tenantDatabase = _client.GetDatabase(dbName);
    }

    public static string CleanDatabaseName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "default";
        var sb = new StringBuilder();
        foreach (char c in name.ToLowerInvariant().Trim())
        {
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('_');
            }
        }
        return sb.Length > 0 ? sb.ToString() : "default";
    }

    private void InitIndexes()
    {
        try
        {
            var userIndexKeys = Builders<UserDoc>.IndexKeys.Ascending(u => u.Username);
            var userIndexOptions = new CreateIndexOptions { Unique = true };
            Users.Indexes.CreateOne(new CreateIndexModel<UserDoc>(userIndexKeys, userIndexOptions));
        }
        catch { }
    }
}

