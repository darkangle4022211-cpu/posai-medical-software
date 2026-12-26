using System;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace POSAI.Online.Models;

public class UserDoc
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("Username")]
    public string Username { get; set; } = string.Empty;

    [BsonElement("PasswordHash")]
    public string PasswordHash { get; set; } = string.Empty;

    [BsonElement("UserRole")]
    public string UserRole { get; set; } = string.Empty; // SuperAdmin, Manager, Employee

    [BsonElement("CreatedBy")]
    public string? CreatedBy { get; set; }

    [BsonElement("StoreId")]
    public string StoreId { get; set; } = string.Empty;

    [BsonElement("IsLocked")]
    public bool IsLocked { get; set; } = false;

    [BsonElement("CreatedAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
