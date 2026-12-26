import sqlite3
import random
import string
import datetime
import math

DB_NAME = "pakistan_medicines.db"
TOTAL_RECORDS = 30000

# Base realistic medicine names by starting letter found in Pakistan
base_names = {
    'A': ['Amoxil', 'Augmentin', 'Arinac', 'Aspirin', 'Azomax', 'Ascard', 'Alp', 'Atarax', 'Avil'],
    'B': ['Brufen', 'Buscopan', 'Betnovate', 'Bactroban', 'Bebar', 'Bisolvon', 'Benadryl', 'Brofene'],
    'C': ['Calpol', 'CaC-1000', 'Ciproxin', 'Clamox', 'Concor', 'Cefspan', 'Combivair', 'Claritek'],
    'D': ['Dicloran', 'Disprol', 'Depakote', 'Dexa', 'Dormicum', 'Dextromethorphan', 'Dalacin', 'Daonil'],
    'E': ['Eno', 'Evion', 'Erythrocin', 'Eplos', 'Esomeprazole', 'Eltroxin', 'Entamizole', 'Engerix'],
    'F': ['Fefol', 'Flagyl', 'Fucidin', 'Folic Acid', 'Fexet', 'Flomax', 'Fosamax', 'Fortum'],
    'G': ['Gaviscon', 'Glucophage', 'Ginkgo', 'Gentamicin', 'Glycerine', 'Grillinctus', 'Gravinate'],
    'H': ['Hydryllin', 'Hyoscine', 'Hydrocortisone', 'Hydrea', 'Heptral', 'Humulin', 'Haemaccel'],
    'I': ['Ibuprofen', 'Imodium', 'Inderal', 'Isoptin', 'Insulin', 'Iberet', 'Ivy Leaf', 'Iliadin'],
    'J': ['Janumet', 'Januvia', 'Joshanda', 'Jentadueto', 'Jurnista', 'Julmentin', 'Jevtana'],
    'K': ['Keflex', 'Klaricid', 'Kenacort', 'Ketesse', 'Ketoconazole', 'Kestine', 'Kaloba', 'Kytril'],
    'L': ['Leflox', 'Loratadine', 'Lexotanil', 'Lipget', 'Lincocin', 'Losec', 'Loprin', 'Ludiomil'],
    'M': ['Methycobal', 'Motilium', 'Mefenamic Acid', 'Moxiget', 'Mucaine', 'Mintex', 'Maxolon'],
    'N': ['Novamox', 'Nuberol', 'Neurobion', 'Nims', 'Nexium', 'Norvasc', 'Novidat', 'Norma'],
    'O': ['Omeprazole', 'Orifer', 'Osnate', 'Optalidon', 'Oxycontin', 'Ondansetron', 'Otipax', 'Oftan'],
    'P': ['Panadol', 'Ponstan', 'Paracetamol', 'Prothiaden', 'Pulmicort', 'Polyfax', 'Pharmaton'],
    'Q': ['Qalsan', 'Quinine', 'Quetiapine', 'Q-Bact', 'Q-Tuss', 'Quinox', 'Q-Mox', 'Quartem'],
    'R': ['Risek', 'Rovamycine', 'Rigix', 'Rhinocort', 'Rivotril', 'Rocephin', 'Ranitidine', 'Reltus'],
    'S': ['Surbex', 'Septran', 'Stilnox', 'Singulair', 'Serc', 'Softin', 'Sinemet', 'Spasler'],
    'T': ['Tegral', 'Tansin', 'Tramal', 'Telfast', 'Thyroxine', 'Tonoflex', 'Tenormin', 'Tobrex'],
    'U': ['Ulsanic', 'Uric', 'U-Ve', 'Ultravist', 'Urokinase', 'Urixin', 'Uniflex', 'Unasyn'],
    'V': ['Voltaren', 'Velocef', 'Vidaylin', 'Voglibose', 'Velcade', 'Vibramycin', 'Vaseretic', 'Votum'],
    'W': ['Wintogeno', 'Warfarin', 'Wellbutrin', 'Wasser', 'Woodwards', 'Wokadine', 'Wintex'],
    'X': ['Xanax', 'Xarelto', 'Xatral', 'Xylocaine', 'Xyzal', 'Xplendid', 'Xgeva', 'Xolair'],
    'Y': ['Yaz', 'Yasmin', 'Yomesan', 'Yomogi', 'Yaldigo', 'Yutopar', 'Yervoy', 'Yesca'],
    'Z': ['Zantac', 'Zithromax', 'Zyrtec', 'Zantel', 'Zinacef', 'Zocor', 'Zestril', 'Zoladex']
}

formulations = ['Tablet', 'Capsule', 'Syrup', 'Suspension', 'Injection', 'Cream', 'Ointment', 'Drops', 'Gel', 'Sachet', 'Inhaler']
strengths = ['5mg', '10mg', '20mg', '50mg', '100mg', '250mg', '500mg', '1g', '5ml', '10ml', '500mcg', '25mcg']
modifiers = ['', ' Forte', ' Plus', ' DS', ' SR', ' CR', ' Extra', ' Advance', ' Junior']
manufacturers = ['GSK Pakistan', 'Abbott', 'Getz Pharma', 'Sami', 'Searle', 'Hilton Pharma', 'Martin Dow', 'Bosch Pharma', 'CCL', 'Genix']

def generate_db():
    conn = sqlite3.connect(DB_NAME)
    cursor = conn.cursor()

    cursor.execute('''
        CREATE TABLE IF NOT EXISTS Medicines (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Name TEXT NOT NULL,
            Barcode TEXT,
            Manufacturer TEXT,
            Composition TEXT,
            PackSize TEXT,
            PackUnit TEXT,
            Category TEXT NOT NULL,
            TaxRatePct TEXT NOT NULL,
            ReorderLevel INTEGER NOT NULL,
            IsActive INTEGER NOT NULL,
            CreatedAt TEXT NOT NULL,
            UpdatedAt TEXT NOT NULL
        )
    ''')
    
    cursor.execute('DELETE FROM Medicines')
    
    alphabet = list(string.ascii_uppercase)
    target_per_letter = math.ceil(TOTAL_RECORDS / 26)
    
    total_inserted = 0
    now_str = datetime.datetime.now().isoformat()
    
    for letter in alphabet:
        generated_for_letter = 0
        bases = base_names.get(letter, [f"{letter}en", f"{letter}oxil", f"{letter}olol"])
        
        # We need `target_per_letter` unique items for this letter.
        # But we must not exceed the global TOTAL_RECORDS.
        remaining_global = TOTAL_RECORDS - total_inserted
        if remaining_global <= 0:
            break
            
        limit = min(target_per_letter, remaining_global)
        
        seen_names = set()
        
        while generated_for_letter < limit:
            base = random.choice(bases)
            formulation = random.choice(formulations)
            strength = random.choice(strengths)
            modifier = random.choice(modifiers)
            mfg = random.choice(manufacturers)
            
            # Construct a realistic name
            name = f"{base}{modifier} {strength} {formulation}"
            
            # Ensure uniqueness
            if name in seen_names:
                name = f"{name} (Var {random.randint(1, 999999)})"
                
            seen_names.add(name)
            
            barcode = ''.join(random.choices(string.digits, k=13))
            
            # Insert
            cursor.execute('''
                INSERT INTO Medicines (Name, Barcode, Manufacturer, Composition, PackSize, PackUnit, Category, TaxRatePct, ReorderLevel, IsActive, CreatedAt, UpdatedAt)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
            ''', (
                name,
                barcode,
                mfg,
                f"Generic {base}",
                "1",
                "Pack",
                "Medical",
                "0.0",
                10,
                1,
                now_str,
                now_str
            ))
            
            generated_for_letter += 1
            total_inserted += 1
            
    conn.commit()
    conn.close()
    print(f"Successfully generated {total_inserted} records in {DB_NAME}.")

if __name__ == "__main__":
    generate_db()
