# Reverse-Engineering Report — Banking Management System (WinForms)

> **Subject:** `banking-system-desktop` — *Banking_Management_System_OOP_Winforms*
> **Type:** C# WinForms desktop application, .NET Framework 4.7.2
> **Analysis date:** 2026-07-23
> **Analyst:** Claude (static analysis only — the app was never built or executed)

---

## 1. What "reverse engineering" meant here, and how it was done

Reverse engineering = recovering the **intended design and behaviour** of a system from its source code, without documentation to lean on. I applied a standard multi-lens static-analysis methodology (the same lenses used by the StackShift `reverse-engineer` skill: backend, frontend, infrastructure, testing, business-context, and decision archaeology), adapted to a single desktop app.

### 1.1 Process

| Step | Action | Tooling |
|------|--------|---------|
| **0. Safety triage** | Treated the repo as untrusted. Scanned for build hooks, committed binaries, network/exec calls, encoded payloads, prompt-injection text. | `grep`, file-tree inspection |
| **1. Structure mapping** | Enumerated every tracked file; classified into layers (UI / BL / DL / data / assets). | `git ls-files`, line counts |
| **2. Entry-point trace** | Located `Main()` → first form, followed the control flow from launch → login → role branch. | `Program.cs`, `Form1.cs` |
| **3. Layer extraction** | Read the Business Layer (model classes) and Data Layer (persistence + logic) in full. | `BL/*.cs`, `DL/*.cs` |
| **4. Feature inventory** | Derived the feature set from form names + DL methods + on-disk data files. | Form catalog, `*.txt` files |
| **5. Data-model recovery** | Reconstructed entities and their persisted schema from the CSV read/write code. | `read_data` / `store*` methods |
| **6. Quality & gap analysis** | Compared the recovered design against best practices for banking/CRUD desktop apps → missing features + code smells. | Manual review |

### 1.2 Scope & confidence

- **High confidence:** architecture, data model, control flow, persistence format, security posture — all read directly from source.
- **Inferred `[I]`:** intent behind ambiguous names, "planned but unfinished" features (empty method bodies, commented-out code).
- **Not done:** dynamic analysis (never executed), UI pixel-level review (WinForms `.Designer.cs` skimmed, not audited).

---

## 2. Results — what the system is

A **single-user desktop banking simulator** used as an OOP teaching project. One person runs the `.exe`; there is no server, no concurrency, no real database. An **Admin** manages customer accounts; a **Customer** performs money operations on their own account. State lives in **flat CSV-style `.txt` files** next to the executable.

### 2.1 Technology facts

| Aspect | Finding |
|--------|---------|
| Language / UI | C# / WinForms |
| Target framework | .NET Framework 4.7.2 (`App.config`, `.csproj`) |
| Third-party dep | `MaterialSkin 2.2.3.1` (UI theming) — only external dependency |
| Persistence | Plain-text CSV files (`customers.txt`, `Users.txt`, `depositHistory.txt`, `withDrawHistory.txt`, `transactHistory.txt`, `sendMoneyPath.txt`, `feedBacks.txt`) |
| Database | None |
| Network | None (only `Process.Start` opens the author's GitHub URL) |
| Tests | None |
| CI/CD / IaC | None |
| Entry point | `Program.cs` → `LogIn` form (defined in `Form1.cs`) |

### 2.2 Architecture

The author deliberately mimics a classic 3-tier layering, but business rules actually live in the **static** Data Layer, so it is closer to procedural code wearing a layered costume.

```mermaid
flowchart TD
    subgraph UI["UI Layer — ~30 WinForms"]
        LOGIN["LogIn (Form1)"]
        ADMIN["AdminWindow + Add/Edit/View/Search"]
        CUST["CustomerWindowPAge + Deposit/Withdraw/Transact/History/Feedback"]
    end
    subgraph BL["Business Layer — anemic model classes"]
        MUSER["MUser (userName, password)"]
        ADM["Admin  = ACCOUNT record"]
        CUST_M["Customer = TRANSACTION record"]
    end
    subgraph DL["Data Layer — static classes (logic lives here)"]
        MUSERDL["MUserDL — auth, users list"]
        ADMINDL["AdminDL — accounts list, balance sum"]
        CUSTDL["CustomerDL — transaction lists + calc"]
    end
    subgraph FS["Persistence — flat text files"]
        F1[("Users.txt")]
        F2[("customers.txt")]
        F3[("*History.txt / feedBacks.txt")]
    end

    LOGIN --> MUSERDL
    ADMIN --> ADMINDL
    ADMIN --> MUSERDL
    CUST --> CUSTDL
    CUST --> ADMINDL
    MUSERDL --> MUSER
    ADMINDL --> ADM
    CUSTDL --> CUST_M
    MUSERDL <--> F1
    ADMINDL <--> F2
    CUSTDL <--> F3
```

### 2.3 Data model (recovered from the CSV read/write code)

Note the misleading names: **`Admin` is actually the account/customer record**, and **`Customer` is actually a transaction record**.

```mermaid
erDiagram
    MUSER ||--|| ACCOUNT : "authenticates as"
    ACCOUNT ||--o{ DEPOSIT : has
    ACCOUNT ||--o{ WITHDRAWAL : has
    ACCOUNT ||--o{ TRANSFER : "sends"
    ACCOUNT ||--o{ FEEDBACK : writes

    MUSER {
        string userName
        string password "plaintext"
    }
    ACCOUNT {
        string name
        string userName
        string password "plaintext"
        string accountType
        string city
        string phoneNumber
        double accountNumber
        double initialDeposit
        double totalMoney
    }
    DEPOSIT {
        string userName
        double amount
        string date
    }
    WITHDRAWAL {
        string userName
        double amount
        string date
    }
    TRANSFER {
        double fromAccountNumber
        double toAccountNumber
        string purpose
        double amount
        string date
    }
    FEEDBACK {
        string userName
        string text
    }
```

### 2.4 Key runtime flows

**Login & role branch** (`Form1.cs:60`, `MUserDL.cs:29`):

```mermaid
flowchart TD
    A[App start] --> B["Clear in-memory lists<br/>read customers.txt + Users.txt"]
    B --> C[User enters username/password]
    C --> D{"checkuser()"}
    D -->|"Admin/admin + 1234<br/>(hardcoded backdoor)"| E[Admin session]
    D -->|match in UsersList| F[Customer session]
    D -->|no match| G["MessageBox: Invalid User"]
    E --> H[AdminWindow]
    F --> I["setCurrent() + CustomerWindowPAge"]
```

**A deposit, end-to-end** (illustrates the persistence pattern):

```mermaid
sequenceDiagram
    participant U as Customer
    participant UI as DepositMoneyCus form
    participant DL as CustomerDL
    participant FS as depositHistory.txt
    U->>UI: enter amount, click Deposit
    UI->>DL: storeDepositHistory(path, Customer{user,amount,date})
    DL->>FS: append "user,amount,date"
    Note over DL,FS: balance is NOT updated on disk here
    U->>UI: open Balance view
    UI->>DL: readDepositHistory() + calculateDepositMoney()
    DL->>DL: re-sum history, mutate Current.TotalMoney
    DL-->>UI: computed balance
```

### 2.5 Feature inventory (what exists today)

```mermaid
flowchart LR
    subgraph Admin
        a1[Login]
        a2[Add customer/user]
        a3[Edit customer]
        a4[Delete customer]
        a5[View customers]
        a6["Search: name / city / phone / account / username"]
        a7[View total money in bank]
        a8[Read feedback]
    end
    subgraph Customer
        c1[Login]
        c2[Deposit]
        c3[Withdraw]
        c4["Transfer / send money"]
        c5[View balance]
        c6["Histories: deposit / withdraw / transact / received"]
        c7[Give feedback]
    end
```

---

## 3. Missing features (categorized by best-practice for banking / account systems)

Categorization is by **implementation effort & risk given this codebase**, not by importance. Many "simple" items are nonetheless important.

### 3.1 Simple (localized change, low risk, hours)

| # | Missing feature | Why it matters | Where it lands |
|---|-----------------|----------------|----------------|
| S1 | **Input validation** on amounts (non-negative, numeric, non-empty) | `double.Parse` throws on bad input; negative deposits corrupt balances | Deposit/Withdraw/Transact forms |
| S2 | **Withdraw/transfer overdraft check** (reject if amount > balance) | A bank must never allow silent negative balances | `WithDrawMoneyCus`, `TransactMoneyCus` |
| S3 | **Logout / switch-user** without restarting the app | Basic session hygiene | Admin/Customer windows |
| S4 | **Confirm dialogs** on delete/transfer | Prevent accidental irreversible actions | Admin delete, transfer |
| S5 | **Consistent date/time stamping** (single format, include time) | History dates are concatenated oddly (`date + field4`) | `CustomerDL` read methods |
| S6 | **`.gitignore`** + stop committing `bin/obj/.vs` | Repo hygiene (already had committed binaries) | repo root |

### 3.2 Medium (cross-cutting or new subsystem, days)

| # | Missing feature | Why it matters | Notes |
|---|-----------------|----------------|-------|
| M1 | **Password hashing + salt** (e.g. PBKDF2) | Passwords are stored/compared in plaintext | Touches `MUser`, `AdminDL`, both files |
| M2 | **Proper authentication model** — remove hardcoded `Admin/1234` backdoor; role field on the account | Backdoor is a critical auth flaw | `MUserDL.checkuser`/`isAdmin` |
| M3 | **Self-registration / "new customer" workflow with unique account-number generation** | Account numbers are user-typed → collisions | Account creation |
| M4 | **Atomic, corruption-safe persistence** (write-temp-then-rename; escape commas) | CSV-by-comma-count breaks on any comma; partial writes corrupt files | All DL `store*` methods |
| M5 | **Transaction integrity / double-entry** for transfers (debit sender *and* credit receiver as one unit) | Transfers currently record a line but do not reliably update both balances | `CustomerDL` transfer path |
| M6 | **Automated test suite** (unit tests on DL logic) | Zero tests today; banking logic is exactly what must be tested | new test project |
| M7 | **Audit log / immutable ledger** | Balances are recomputed, not authoritative; no tamper trail | new subsystem |
| M8 | **Statement / receipt export (PDF/CSV)** | Standard for account systems | reporting |

### 3.3 Complex (architectural, weeks)

| # | Missing feature | Why it matters | Notes |
|---|-----------------|----------------|-------|
| C1 | **Real database with ACID transactions** (SQLite/SQL Server + EF) replacing flat files | Flat files can't give atomicity, concurrency, or integrity a bank needs | Rewrite DL |
| C2 | **Multi-user / concurrency support** | Today it's single-process, single-user; real banking is concurrent | Requires DB + locking/optimistic concurrency |
| C3 | **Interest, fees, account-type rules, scheduled/recurring transactions** | Core banking domain logic entirely absent | Domain layer |
| C4 | **Regulatory concerns: KYC, transaction limits, encryption at rest, PII protection** | Legal baseline for financial data | Cross-cutting |
| C5 | **Client–server / API split** (desktop client → backend service) | Enables real deployment, central data, auth | Major re-architecture |
| C6 | **Role/permission system** beyond the binary admin/customer | Tellers, auditors, managers, etc. | AuthZ subsystem |

---

## 4. Code smells

Full catalog found, then the **5 most critical** with fixes.

**All smells observed:** plaintext passwords · hardcoded admin backdoor · duplicated `parse_data` in 3 classes · fragile comma-counting CSV parser · misleading class names (`Admin`=account, `Customer`=transaction) · balance recomputed with side-effects (mutating `TotalMoney` while summing) · field-count mismatch bug in `storeCustomer` · static mutable global state everywhere · no input validation / `double.Parse` on raw input · file handles not in `using` (leak on exception) · dead/leftover files (`practice.cs`, `New.cs`, `UserControl1.cs`) and blocks of commented-out code · `storeAllDepositHistory` empty stub · magic file-path strings repeated.

### The 5 most critical

---

#### 🔴 #1 — Plaintext password storage & comparison

**Where:** `MUserDL.cs:33-38`, `AdminDL` (`customers.txt` field 3), `Users.txt`.
**Smell:** Credentials are written to disk and compared as raw strings. Anyone opening `Users.txt`/`customers.txt` sees every password.

```csharp
// current
if (storedUser.UserName == user.UserName && storedUser.Password == user.Password)
```

**Fix:** store only a salted hash; compare hashes.

```csharp
// BL/PasswordHasher.cs
public static class PasswordHasher
{
    public static string Hash(string password)
    {
        byte[] salt = new byte[16];
        using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
            rng.GetBytes(salt);
        using (var pbkdf2 = new System.Security.Cryptography.Rfc2898DeriveBytes(
                   password, salt, 100_000, System.Security.Cryptography.HashAlgorithmName.SHA256))
        {
            byte[] hash = pbkdf2.GetBytes(32);
            return $"{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
        }
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split(':');
        byte[] salt = Convert.FromBase64String(parts[0]);
        byte[] expected = Convert.FromBase64String(parts[1]);
        using (var pbkdf2 = new System.Security.Cryptography.Rfc2898DeriveBytes(
                   password, salt, 100_000, System.Security.Cryptography.HashAlgorithmName.SHA256))
        {
            return System.Security.Cryptography.CryptographicOperations
                       .FixedTimeEquals(pbkdf2.GetBytes(32), expected);
        }
    }
}
// checkuser: if (storedUser.UserName == user.UserName && PasswordHasher.Verify(user.Password, storedUser.Password))
```

---

#### 🔴 #2 — Hardcoded admin backdoor

**Where:** `MUserDL.cs:29-31` and `isAdmin` (`MUserDL.cs:43`).
**Smell:** `Admin`/`admin` + `1234` always authenticates as admin, independent of any stored data; role is decided by string-matching the username.

```csharp
if ((user.UserName == "Admin" || user.UserName == "admin") && user.Password == "1234")
    return user;
```

**Fix:** make role a real attribute of the account and remove the literal.

```csharp
// add to the account model:  public string Role { get; set; }  // "Admin" | "Customer"
public static MUser CheckUser(MUser input)
{
    return UsersList.FirstOrDefault(u =>
        u.UserName == input.UserName && PasswordHasher.Verify(input.Password, u.Password));
}
public static bool IsAdmin(Account a) => a.Role == "Admin";
```

Seed the first admin via a provisioning step (or a one-time first-run setup), never a compiled-in credential.

---

#### 🔴 #3 — Fragile CSV parser + duplicated 4× across classes

**Where:** identical `parse_data` in `MUserDL.cs:52`, `AdminDL.cs:38`, `CustomerDL.cs:171`; hand-built lines in every `store*`.
**Smell:** Records are split by *counting commas*. Any comma inside a name/city/feedback shifts every field; empty fields silently vanish; the logic is copy-pasted three times (DRY violation).

**Fix:** one serialization helper with proper escaping (or a CSV library like `CsvHelper`). Minimal in-repo version:

```csharp
// DL/Csv.cs
public static class Csv
{
    public static string Join(params string[] fields) =>
        string.Join(",", fields.Select(Escape));

    public static string[] Split(string line)
    {
        var result = new List<string>(); var sb = new StringBuilder(); bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (q) { if (c == '"' && i + 1 < line.Length && line[i+1]=='"') { sb.Append('"'); i++; }
                     else if (c == '"') q = false; else sb.Append(c); }
            else { if (c == '"') q = true; else if (c == ',') { result.Add(sb.ToString()); sb.Clear(); }
                    else sb.Append(c); }
        }
        result.Add(sb.ToString());
        return result.ToArray();
    }

    private static string Escape(string f) =>
        f.Contains(",") || f.Contains("\"") ? $"\"{f.Replace("\"", "\"\"")}\"" : f;
}
// read:  var f = Csv.Split(record); string name = f[0]; ...
// write: file.WriteLine(Csv.Join(a.Name, a.UserName, ...));
```

---

#### 🔴 #4 — Balance recomputed with hidden side-effects (no single source of truth)

**Where:** `CustomerDL.cs:188-259` (`calculateDepositMoney` etc.).
**Smell:** Each `calculate*` method **mutates `AdminDL.Current.TotalMoney`** while summing history. Call any of them twice and the balance double-counts. The commented-out `read...`/`.Clear()` lines show the author fighting this. Balance is derived, non-idempotent, and order-dependent.

```csharp
foreach (Customer C in depositList)
    if (AdminDL.Current.UserName == C.UserName)
    {
        total += C.DepositMoney;
        AdminDL.Current.TotalMoney += C.DepositMoney; // side-effect on shared global
    }
```

**Fix:** make the calculators **pure** (compute, don't mutate) and derive balance once from the full ledger.

```csharp
public static double SumDeposits(string user) =>
    depositList.Where(c => c.UserName == user).Sum(c => c.DepositMoney);
public static double SumWithdrawals(string user) =>
    withDrawList.Where(c => c.UserName == user).Sum(c => c.WithDrawMoney);
// ... transfers out / received in likewise

public static double Balance(string user) =>
    SumDeposits(user) + SumReceived(user) - SumWithdrawals(user) - SumTransfersOut(user);
// TotalMoney is never mutated as a side-effect; UI reads Balance(user) on demand.
```

---

#### 🔴 #5 — Field-count mismatch bug in `storeCustomer` (real data-corruption bug)

**Where:** `AdminDL.cs` `storeCustomer` vs `storeAllCustomers` vs `read_data`.
**Smell:** `storeCustomer` writes `IntialDeposit` **twice** (producing an extra column), but `storeAllCustomers` and `read_data` use 9 fields. A record appended via `storeCustomer` is misaligned when re-read → wrong balances / parse errors.

```csharp
// storeCustomer (buggy): ...+ A.IntialDeposit + "," + A.IntialDeposit + "," + A.TotalMoney
// storeAllCustomers:     ...+ A.IntialDeposit + "," + A.TotalMoney
```

**Fix:** single serializer for the account record used by *both* write paths (eliminates the divergence at the root):

```csharp
private static string Serialize(Admin a) => Csv.Join(
    a.Name, a.UserName, a.Password, a.AccountType, a.City,
    a.PhoneNumber, a.AccountNumber.ToString(), a.IntialDeposit.ToString(), a.TotalMoney.ToString());

public static void StoreCustomer(Admin a, string path)   // append
{ using (var f = new StreamWriter(path, append: true)) f.WriteLine(Serialize(a)); }

public static void StoreAllCustomers(string path)        // rewrite
{ using (var f = new StreamWriter(path, append: false))
      foreach (var a in CustomersList) f.WriteLine(Serialize(a)); }
```

*(Bonus: wrapping the writer in `using` also fixes the unclosed-handle-on-exception smell.)*

---

## 5. Summary

| Dimension | Verdict |
|-----------|---------|
| **Purpose achieved** | Yes — demonstrates layered WinForms + OOP for a student project |
| **Production-ready** | No — flat-file storage, plaintext creds, backdoor, no atomicity, no tests |
| **Biggest structural gap** | No database / no transactional integrity (C1) |
| **Biggest safety gap** | Plaintext passwords + hardcoded admin backdoor (#1, #2) |
| **Highest-value quick wins** | Input validation + overdraft checks (S1, S2), password hashing (M1/#1) |
| **Root cause of several bugs** | Duplicated ad-hoc serialization → fix once with a shared CSV helper (#3, #5) |

The five critical smells are not independent: **#3 and #5 share one fix** (a single CSV serializer), and **#1 and #2 share one fix** (a real auth/role model). Two well-scoped refactors therefore neutralize four of the five.
