-- ============================================================================
-- POSAI schema v1
-- Offline-first medical-store POS. All money in PKR, all dates in ISO-8601.
-- FEFO invariant: every batch lookup orders by ExpiryDate ASC, Id ASC.
-- ============================================================================

PRAGMA foreign_keys = ON;
PRAGMA journal_mode = WAL;       -- concurrent reads while a write is in flight
PRAGMA synchronous = NORMAL;     -- safe with WAL, fast on consumer SSDs
PRAGMA temp_store = MEMORY;

-- ----------------------------------------------------------------------------
-- Medicines master
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS Medicines (
    Id              INTEGER PRIMARY KEY AUTOINCREMENT,
    Name            TEXT    NOT NULL,
    Barcode         TEXT,
    Manufacturer    TEXT,
    Composition     TEXT,                                          -- active ingredients
    PackSize        TEXT,                                          -- "20 tablets", "100ml"
    PackUnit        TEXT,                                          -- strip / bottle / box
    Category        TEXT    NOT NULL DEFAULT 'Medical',            -- Category: Medical, Cosmetics, Nursing
    PiecesPerPack   INTEGER NOT NULL DEFAULT 1,                    -- how many individual pieces in one pack
    TaxRatePct      REAL    NOT NULL DEFAULT 0,                    -- per-medicine GST
    ReorderLevel    INTEGER NOT NULL DEFAULT 0,
    IsActive        INTEGER NOT NULL DEFAULT 1,
    CreatedAt       TEXT    NOT NULL DEFAULT (datetime('now')),
    UpdatedAt       TEXT    NOT NULL DEFAULT (datetime('now'))
);
CREATE INDEX IF NOT EXISTS IX_Medicines_Barcode ON Medicines(Barcode);
CREATE INDEX IF NOT EXISTS IX_Medicines_Name    ON Medicines(Name);

-- ----------------------------------------------------------------------------
-- Suppliers (for purchase receipts)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS Suppliers (
    Id              INTEGER PRIMARY KEY AUTOINCREMENT,
    Name            TEXT    NOT NULL,
    ContactPerson   TEXT,
    Phone           TEXT,
    Address         TEXT,
    OpeningBalance  REAL    NOT NULL DEFAULT 0.0,
    CurrentBalance  REAL    NOT NULL DEFAULT 0.0,
    IsActive        INTEGER NOT NULL DEFAULT 1,
    CreatedAt       TEXT    NOT NULL DEFAULT (datetime('now'))
);
CREATE INDEX IF NOT EXISTS IX_Suppliers_Name ON Suppliers(Name);

-- ----------------------------------------------------------------------------
-- Batches — the inventory layer. FEFO is honoured by the (MedicineId, ExpiryDate, Id) index.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS Batches (
    Id                INTEGER PRIMARY KEY AUTOINCREMENT,
    MedicineId        INTEGER NOT NULL,
    SupplierId        INTEGER,
    BatchNo           TEXT    NOT NULL,
    ExpiryDate        TEXT    NOT NULL,                            -- ISO-8601 (yyyy-MM-dd)
    QuantityOnHand    INTEGER NOT NULL DEFAULT 0,
    PurchasePrice     REAL    NOT NULL DEFAULT 0,                  -- per unit cost
    MRP               REAL    NOT NULL DEFAULT 0,                  -- per unit retail
    CreatedAt         TEXT    NOT NULL DEFAULT (datetime('now')),
    UpdatedAt         TEXT    NOT NULL DEFAULT (datetime('now')),
    PaymentMethod     TEXT,
    FOREIGN KEY (MedicineId) REFERENCES Medicines(Id) ON DELETE RESTRICT,
    FOREIGN KEY (SupplierId) REFERENCES Suppliers(Id) ON DELETE SET NULL
);
CREATE INDEX IF NOT EXISTS IX_Batches_MedicineId      ON Batches(MedicineId);
CREATE INDEX IF NOT EXISTS IX_Batches_SupplierId      ON Batches(SupplierId);
-- Critical FEFO index — checkout lookups scan this and stop at first non-empty row.
CREATE INDEX IF NOT EXISTS IX_Batches_Medicine_FEFO   ON Batches(MedicineId, ExpiryDate ASC, Id ASC);

-- ----------------------------------------------------------------------------
-- Customers (full accounts: opening balance, running balance, statements)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS Customers (
    Id                INTEGER PRIMARY KEY AUTOINCREMENT,
    Name              TEXT    NOT NULL,
    Phone             TEXT,
    Address           TEXT,
    OpeningBalance    REAL    NOT NULL DEFAULT 0,
    CurrentBalance    REAL    NOT NULL DEFAULT 0,                  -- positive => they owe us
    IsActive          INTEGER NOT NULL DEFAULT 1,
    CreatedAt         TEXT    NOT NULL DEFAULT (datetime('now')),
    UpdatedAt         TEXT    NOT NULL DEFAULT (datetime('now'))
);
CREATE INDEX IF NOT EXISTS IX_Customers_Phone ON Customers(Phone);
CREATE INDEX IF NOT EXISTS IX_Customers_Name  ON Customers(Name);

-- ----------------------------------------------------------------------------
-- Invoices (header)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS Invoices (
    Id                INTEGER PRIMARY KEY AUTOINCREMENT,
    InvoiceNo         TEXT    NOT NULL UNIQUE,                     -- human-readable, e.g. INV-20260710-0001
    CustomerId        INTEGER,                                     -- NULL for walk-in cash
    CustomerName      TEXT,                                        -- snapshot
    CustomerPhone     TEXT,                                        -- snapshot
    InvoiceDate       TEXT    NOT NULL DEFAULT (datetime('now')),
    Subtotal          REAL    NOT NULL DEFAULT 0,
    DiscountAmount    REAL    NOT NULL DEFAULT 0,                  -- bill-level discount
    TaxAmount         REAL    NOT NULL DEFAULT 0,
    GrandTotal        REAL    NOT NULL DEFAULT 0,
    PaidAmount        REAL    NOT NULL DEFAULT 0,
    PaymentStatus     TEXT    NOT NULL DEFAULT 'Paid',             -- Paid | Partial | Credit
    PaymentMethod     TEXT    NOT NULL DEFAULT 'Cash',             -- Cash | Card | Credit | Mixed
    Notes             TEXT,
    CreatedAt         TEXT    NOT NULL DEFAULT (datetime('now')),
    FOREIGN KEY (CustomerId) REFERENCES Customers(Id) ON DELETE SET NULL
);
CREATE INDEX IF NOT EXISTS IX_Invoices_Date     ON Invoices(InvoiceDate);
CREATE INDEX IF NOT EXISTS IX_Invoices_Customer ON Invoices(CustomerId);
CREATE INDEX IF NOT EXISTS IX_Invoices_No       ON Invoices(InvoiceNo);

-- ----------------------------------------------------------------------------
-- Invoice items — tax rate, prices, batch reference all snapshotted at sale time.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS InvoiceItems (
    Id                INTEGER PRIMARY KEY AUTOINCREMENT,
    InvoiceId         INTEGER NOT NULL,
    MedicineId        INTEGER NOT NULL,
    MedicineName      TEXT    NOT NULL,                            -- snapshot
    BatchId           INTEGER,                                     -- NULL for manual out-of-stock items
    BatchNo           TEXT,                                        -- snapshot
    ExpiryDate        TEXT,                                        -- snapshot (for receipt display)
    Quantity          INTEGER NOT NULL,
    UnitPrice         REAL    NOT NULL,                            -- MRP at sale time, snapshot
    DiscountPct       REAL    NOT NULL DEFAULT 0,
    DiscountAmount    REAL    NOT NULL DEFAULT 0,
    LineSubtotal      REAL    NOT NULL,                            -- qty * unit_price
    TaxRatePct        REAL    NOT NULL,
    TaxAmount         REAL    NOT NULL,
    LineTotal         REAL    NOT NULL,                            -- subtotal - discount + tax
    IsManualItem      INTEGER NOT NULL DEFAULT 0,
    FOREIGN KEY (InvoiceId)  REFERENCES Invoices(Id)  ON DELETE CASCADE,
    FOREIGN KEY (BatchId)    REFERENCES Batches(Id)    ON DELETE SET NULL
);
CREATE INDEX IF NOT EXISTS IX_InvoiceItems_Invoice  ON InvoiceItems(InvoiceId);
CREATE INDEX IF NOT EXISTS IX_InvoiceItems_Medicine ON InvoiceItems(MedicineId);
CREATE INDEX IF NOT EXISTS IX_InvoiceItems_Batch    ON InvoiceItems(BatchId);

-- ----------------------------------------------------------------------------
-- Held bills — DB-backed so a crash or power blip never loses a parked cart.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS HeldBills (
    Id          INTEGER PRIMARY KEY AUTOINCREMENT,
    Label       TEXT    NOT NULL,                                  -- cashier-named, e.g. "Aunty - pending"
    CartJson    TEXT    NOT NULL,                                  -- serialized list of CartLineDto
    CustomerId  INTEGER,
    HeldAt      TEXT    NOT NULL DEFAULT (datetime('now')),
    FOREIGN KEY (CustomerId) REFERENCES Customers(Id) ON DELETE SET NULL
);
CREATE INDEX IF NOT EXISTS IX_HeldBills_HeldAt ON HeldBills(HeldAt);

-- ----------------------------------------------------------------------------
-- Returns — stock goes back to the original batch. FEFO ledger stays correct.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS Returns (
    Id                  INTEGER PRIMARY KEY AUTOINCREMENT,
    ReturnNo            TEXT    NOT NULL UNIQUE,
    OriginalInvoiceId   INTEGER NOT NULL,
    CustomerId          INTEGER,
    ReturnDate          TEXT    NOT NULL DEFAULT (datetime('now')),
    RefundAmount        REAL    NOT NULL DEFAULT 0,
    Notes               TEXT,
    FOREIGN KEY (OriginalInvoiceId) REFERENCES Invoices(Id)   ON DELETE RESTRICT,
    FOREIGN KEY (CustomerId)        REFERENCES Customers(Id)  ON DELETE SET NULL
);
CREATE INDEX IF NOT EXISTS IX_Returns_Invoice ON Returns(OriginalInvoiceId);
CREATE INDEX IF NOT EXISTS IX_Returns_Date    ON Returns(ReturnDate);

CREATE TABLE IF NOT EXISTS ReturnItems (
    Id                      INTEGER PRIMARY KEY AUTOINCREMENT,
    ReturnId                INTEGER NOT NULL,
    OriginalInvoiceItemId   INTEGER NOT NULL,
    MedicineId              INTEGER NOT NULL,
    BatchId                 INTEGER,                              -- which batch the stock returns to
    Quantity                INTEGER NOT NULL,
    UnitPrice               REAL    NOT NULL,
    LineRefund              REAL    NOT NULL,
    FOREIGN KEY (ReturnId)              REFERENCES Returns(Id)      ON DELETE CASCADE,
    FOREIGN KEY (OriginalInvoiceItemId) REFERENCES InvoiceItems(Id) ON DELETE RESTRICT,
    FOREIGN KEY (BatchId)               REFERENCES Batches(Id)      ON DELETE SET NULL
);
CREATE INDEX IF NOT EXISTS IX_ReturnItems_Return ON ReturnItems(ReturnId);

-- ----------------------------------------------------------------------------
-- Stock movements — append-only audit ledger. FEFO invariant check lives here.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS StockMovements (
    Id              INTEGER PRIMARY KEY AUTOINCREMENT,
    MedicineId      INTEGER NOT NULL,
    BatchId         INTEGER,
    MovementType    TEXT    NOT NULL,                              -- Purchase | Sale | Return | Adjustment
    QuantityDelta   INTEGER NOT NULL,                              -- +in, -out
    ReferenceType   TEXT,                                          -- Invoice | Return | Purchase | Manual
    ReferenceId     INTEGER,
    Notes           TEXT,
    MovedAt         TEXT    NOT NULL DEFAULT (datetime('now')),
    FOREIGN KEY (MedicineId) REFERENCES Medicines(Id) ON DELETE RESTRICT,
    FOREIGN KEY (BatchId)    REFERENCES Batches(Id)   ON DELETE SET NULL
);
CREATE INDEX IF NOT EXISTS IX_StockMovements_Medicine ON StockMovements(MedicineId);
CREATE INDEX IF NOT EXISTS IX_StockMovements_Batch    ON StockMovements(BatchId);
CREATE INDEX IF NOT EXISTS IX_StockMovements_Date     ON StockMovements(MovedAt);

-- ----------------------------------------------------------------------------
-- Customer payments — receipts against outstanding credit balance.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS CustomerPayments (
    Id            INTEGER PRIMARY KEY AUTOINCREMENT,
    CustomerId    INTEGER NOT NULL,
    Amount        REAL    NOT NULL,
    PaymentDate   TEXT    NOT NULL DEFAULT (datetime('now')),
    Notes         TEXT,
    FOREIGN KEY (CustomerId) REFERENCES Customers(Id) ON DELETE RESTRICT
);
CREATE INDEX IF NOT EXISTS IX_CustomerPayments_Customer ON CustomerPayments(CustomerId);
CREATE INDEX IF NOT EXISTS IX_CustomerPayments_Date     ON CustomerPayments(PaymentDate);

-- ----------------------------------------------------------------------------
-- Backup log
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS BackupLog (
    Id                INTEGER PRIMARY KEY AUTOINCREMENT,
    BackupAt          TEXT    NOT NULL DEFAULT (datetime('now')),
    LocalFilePath     TEXT    NOT NULL,
    RemoteFileId      TEXT,                                        -- Google Drive file id, NULL if not uploaded
    RemoteUrl         TEXT,
    Status            TEXT    NOT NULL,                            -- Success | Failed
    ErrorMessage      TEXT
);

-- ----------------------------------------------------------------------------
-- Settings (key-value)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS Settings (
    Key         TEXT PRIMARY KEY,
    Value       TEXT NOT NULL,
    UpdatedAt   TEXT NOT NULL DEFAULT (datetime('now'))
);

INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('StoreName',         'POSAI Pharmacy');
INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('StoreAddress',      '');
INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('StorePhone',        '');
INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('TaxId',             '');
INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('Currency',          'PKR');
INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('CurrencySymbol',    'Rs.');
INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('BackupEnabled',     'true');
INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('BackupTime',        '02:00');
INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('BackupFolderId',    '');     -- Google Drive folder id
INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('GroqApiKey',        '');
INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('GroqEnabled',       'false');
INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('InvoicePrefix',     'INV');
INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('NextInvoiceSeq',    '1');
INSERT OR IGNORE INTO Settings (Key, Value) VALUES ('NextReturnSeq',     '1');

-- ----------------------------------------------------------------------------
-- System Security & Licensing Tables
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS Users (
    UserID INTEGER PRIMARY KEY AUTOINCREMENT,
    Username TEXT NOT NULL UNIQUE,
    PasswordHash TEXT NOT NULL, -- SHA256 hashed
    UserRole TEXT NOT NULL,     -- 'Admin' or 'Employee'
    CreatedBy TEXT,
    LicenseKey TEXT,
    IsLocked INTEGER DEFAULT 0
);

CREATE TABLE IF NOT EXISTS LicenseRegistry (
    LicenseID INTEGER PRIMARY KEY AUTOINCREMENT,
    EncryptedKey TEXT NOT NULL,
    ExpirationDate TEXT NOT NULL, -- YYYY-MM-DD
    IsBlocked INTEGER DEFAULT 0
);

-- ----------------------------------------------------------------------------
-- Seed Data (Suppliers, Medicines, Batches, Customers)
-- ----------------------------------------------------------------------------
INSERT OR IGNORE INTO Suppliers (Id, Name, ContactPerson, Phone, Address, IsActive) VALUES 
(1, 'Allied Distributors', 'Imran Khan', '0300-1234567', 'Main Boulevard, Lahore', 1),
(2, 'City Med Distributors', 'Zafar Iqbal', '0321-7654321', 'Katchery Road, Multan', 1);

INSERT OR IGNORE INTO Medicines (Id, Name, Barcode, Manufacturer, Composition, PackSize, PackUnit, PiecesPerPack, TaxRatePct, ReorderLevel, IsActive) VALUES
(1, 'Panadol 500mg', '11111111', 'GSK', 'Paracetamol', '20 tablets', 'strip', 200, 0, 50, 1),
(2, 'Brufen 400mg', '22222222', 'Abbott', 'Ibuprofen', '30 tablets', 'strip', 30, 0, 20, 1),
(3, 'Augmentin 625mg', '33333333', 'GSK', 'Co-Amoxiclav (Amoxicillin + Clavulanic Acid)', '6 tablets', 'strip', 6, 17, 10, 1),
(4, 'Amoxil 500mg', '44444444', 'GSK', 'Amoxicillin', '10 capsules', 'strip', 100, 0, 30, 1),
(5, 'Disprol 500mg', '55555555', 'Reckitt', 'Paracetamol', '20 tablets', 'strip', 200, 0, 40, 1);

-- Panadol - Batch B (Expires first among active stock, should be selected first by FEFO)
INSERT OR IGNORE INTO Batches (Id, MedicineId, SupplierId, BatchNo, ExpiryDate, QuantityOnHand, PurchasePrice, MRP) VALUES
(1, 1, 1, 'PAN-B02', '2026-10-31', 30, 2.0, 2.5),
-- Panadol - Batch A (Expires later, selected second)
(2, 1, 1, 'PAN-A01', '2028-06-30', 100, 2.0, 2.5),
-- Panadol - Batch C (Expired, should not be selected)
(3, 1, 1, 'PAN-C03', '2025-12-31', 15, 2.0, 2.5);

INSERT OR IGNORE INTO Batches (Id, MedicineId, SupplierId, BatchNo, ExpiryDate, QuantityOnHand, PurchasePrice, MRP) VALUES
(4, 2, 2, 'BRU-001', '2027-12-31', 80, 5.0, 6.0),
(5, 3, 1, 'AUG-001', '2027-08-31', 0, 20.0, 25.0),
(6, 4, 1, 'AMX-001', '2027-09-30', 50, 8.0, 10.0);

INSERT OR IGNORE INTO Customers (Id, Name, Phone, Address, OpeningBalance, CurrentBalance, IsActive) VALUES
(1, 'Alice Smith', '0333-1112223', 'DHA Phase 5, Lahore', 0, 1250.0, 1),
(2, 'Bob Johnson', '0345-4445556', 'Gulberg III, Lahore', 100.0, 100.0, 1);
