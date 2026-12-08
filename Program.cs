using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;


// Гаманець створює пару ключів ECDSA: закритий ключ для підпису,
// відкритий — для перевірки підпису.
class Wallet : IDisposable
{
    private readonly ECDsa privateKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public string PublicKey { get; }
    public string Address { get; }

    public Wallet()
    {
        byte[] publicKeyBytes = privateKey.ExportSubjectPublicKeyInfo();
        PublicKey = Convert.ToBase64String(publicKeyBytes);
        Address = Convert.ToHexString(SHA256.HashData(publicKeyBytes));
    }

    public byte[] SignData(byte[] data) =>
        privateKey.SignData(data, HashAlgorithmName.SHA256);

    public void Dispose() => privateKey.Dispose();
}

class Transaction
{
    public string TransactionId { get; set; }
    public string FromUser { get; set; }
    public string ToUser { get; set; }
    public decimal Amount { get; set; }
    public bool IsCoinbase { get; set; }
    public string PublicKey { get; private set; } = "";
    public string Signature { get; private set; } = "";

    private byte[] GetDataToSign()
    {
        string data = $"{TransactionId}|{FromUser}|{ToUser}|{Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{IsCoinbase}";
        return Encoding.UTF8.GetBytes(data);
    }

    public void Sign(Wallet wallet)
    {
        PublicKey = wallet.PublicKey;
        Signature = Convert.ToBase64String(wallet.SignData(GetDataToSign()));
    }

    public bool VerifySignature()
    {
        if (IsCoinbase) return true;
        try
        {
            if (string.IsNullOrWhiteSpace(PublicKey) || string.IsNullOrWhiteSpace(Signature))
                return false;

            byte[] publicKeyBytes = Convert.FromBase64String(PublicKey);
            byte[] signatureBytes = Convert.FromBase64String(Signature);

            // Адрес відправника має відповідати відкритому ключу підписанта.
            string signerAddress = Convert.ToHexString(SHA256.HashData(publicKeyBytes));
            if (!string.Equals(FromUser, signerAddress, StringComparison.Ordinal))
                return false;

            using ECDsa verifier = ECDsa.Create();
            verifier.ImportSubjectPublicKeyInfo(publicKeyBytes, out _);
            return verifier.VerifyData(GetDataToSign(), signatureBytes, HashAlgorithmName.SHA256);
        }
        catch (CryptographicException) { return false; }
        catch (FormatException) { return false; }
    }

    public Transaction(string transactionId, string fromUser, string toUser, decimal amount, bool isCoinbase = false)
    {
        TransactionId = transactionId;
        FromUser = fromUser;
        ToUser = toUser;
        Amount = amount;
        IsCoinbase = isCoinbase;
    }

    public bool IsValid()
    {
        if (IsCoinbase)
            return !string.IsNullOrWhiteSpace(TransactionId)
                && FromUser == "COINBASE"
                && !string.IsNullOrWhiteSpace(ToUser)
                && Amount > 0;

        return !string.IsNullOrWhiteSpace(TransactionId)
            && !string.IsNullOrWhiteSpace(FromUser)
            && !string.IsNullOrWhiteSpace(ToUser)
            && FromUser != ToUser
            && Amount > 0;
    }
}

class Block
{
    public int Index { get; set; }
    public string Data { get; set; }
    public string Author { get; set; }
    public DateTime Timestamp { get; set; }
    public string PreviousHash { get; set; }
    public string Hash { get; set; } = "";
    public int Nonce { get; set; }
    public List<Transaction> Transactions { get; set; } = new();

    public Block(int index, string data, string author, string previousHash,
        List<Transaction>? transactions = null)
    {
        Index = index;
        Data = data;
        Author = author;
        Timestamp = DateTime.UtcNow;
        PreviousHash = previousHash;
        Transactions = transactions ?? new List<Transaction>();
    }
}

class HashingService
{
    public static string ComputeHash(Block block)
    {
        string transactionData = string.Join(";", block.Transactions.Select(t =>
            $"{t.TransactionId},{t.FromUser},{t.ToUser},{t.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)},{t.IsCoinbase},{t.PublicKey},{t.Signature}"));
        string text = $"{block.Index}|{block.Data}|{block.Author}|{block.Timestamp:O}|{block.PreviousHash}|{block.Nonce}|{transactionData}";
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes);
    }
}

class Blockchain
{
    public List<Block> Chain { get; set; } = new();
    public int Difficulty { get; set; } = 2;

    public void AddBlock(string data, string author, List<Transaction>? transactions = null)
    {
        string previousHash = Chain.Count == 0 ? "0" : Chain[^1].Hash;
        Block block = new Block(Chain.Count, data, author, previousHash, transactions);
        MiningService.MineSingle(block, Difficulty);
        Chain.Add(block);
    }

    // Створює блок із Coinbase-транзакцією — винагородою майнеру.
    public void AddMiningRewardBlock(string minerAddress, decimal reward)
    {
        if (reward <= 0) throw new ArgumentOutOfRangeException(nameof(reward), "Винагорода має бути більшою за нуль.");
        var coinbase = new Transaction($"COINBASE-{Guid.NewGuid():N}", "COINBASE", minerAddress, reward, true);
        AddBlock($"Mining reward: {reward:F2}", minerAddress, new List<Transaction> { coinbase });
    }

    // Сумуємо тільки Coinbase-транзакції в усіх блоках. Звичайні перекази не враховуються.
    public decimal GetTotalMinedCoins() => Chain
        .SelectMany(block => block.Transactions)
        .Where(transaction => transaction.IsCoinbase)
        .Sum(transaction => transaction.Amount);

    public void PrintMiningStatistics()
    {
        decimal total = GetTotalMinedCoins();
        int rewards = Chain.SelectMany(block => block.Transactions).Count(transaction => transaction.IsCoinbase);
        Console.WriteLine("\n========== MINING STATISTICS ==========");
        Console.WriteLine($"Кількість Coinbase-транзакцій: {rewards}");
        Console.WriteLine($"Усього створено монет: {total:F2}");
        Console.WriteLine("=======================================");
    }

    public async Task AddBlockAsync(string data, string author, int difficulty)
    {
        string previousHash = Chain.Count == 0 ? "0" : Chain[^1].Hash;
        Block block = new Block(Chain.Count, data, author, previousHash);
        Task mining = Task.Run(() => MiningService.MineSingle(block, difficulty));

        while (!mining.IsCompleted)
        {
            Console.WriteLine("Main program is working while mining...");
            await Task.WhenAny(mining, Task.Delay(300));
        }

        await mining;
        Chain.Add(block);
    }

    public Block? FindByIndex(int index) => Chain.Find(block => block.Index == index);

    public List<Block> FindByText(string text) =>
        Chain.FindAll(block => block.Data.Contains(text, StringComparison.OrdinalIgnoreCase));

    public bool IsValid() => IsValid(out _);

    public bool IsValid(out int wrongIndex)
    {
        wrongIndex = -1;
        for (int i = 0; i < Chain.Count; i++)
        {
            Block block = Chain[i];
            if (block.Hash != HashingService.ComputeHash(block)
                || !block.Hash.StartsWith(new string('0', Difficulty))
                || block.PreviousHash != (i == 0 ? "0" : Chain[i - 1].Hash)
                || block.Index != i)
            {
                wrongIndex = block.Index;
                return false;
            }
        }
        return true;
    }

    // Повна перевірка цілісності блокчейна з конкретними причинами помилок.
    public bool AuditBlockchain()
    {
        Console.WriteLine("\n========== BLOCKCHAIN AUDIT ==========");
        bool isValid = true;
        HashSet<string> transactionIds = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < Chain.Count; i++)
        {
            Block block = Chain[i];
            bool blockHasErrors = false;

            if (block.Index != i)
            {
                Console.WriteLine($"[ERROR] Block #{block.Index}: неправильний Index, очікувався {i}.");
                blockHasErrors = true;
            }

            string expectedPreviousHash = i == 0 ? "0" : Chain[i - 1].Hash;
            if (block.PreviousHash != expectedPreviousHash)
            {
                Console.WriteLine($"[ERROR] Block #{block.Index}: PreviousHash не відповідає попередньому блоку.");
                blockHasErrors = true;
            }

            string calculatedHash = HashingService.ComputeHash(block);
            if (block.Hash != calculatedHash)
            {
                Console.WriteLine($"[ERROR] Block #{block.Index}: Hash mismatch — дані блоку були змінені.");
                blockHasErrors = true;
            }

            if (!block.Hash.StartsWith(new string('0', Difficulty)))
            {
                Console.WriteLine($"[ERROR] Block #{block.Index}: Hash не відповідає складності майнінгу.");
                blockHasErrors = true;
            }

            foreach (Transaction transaction in block.Transactions)
            {
                if (!transaction.IsValid())
                {
                    Console.WriteLine($"[ERROR] Block #{block.Index}: невалідна транзакція {transaction.TransactionId} (перевірте ID, користувачів та Amount > 0).");
                    blockHasErrors = true;
                }

                if (!transaction.VerifySignature())
                {
                    Console.WriteLine($"[ERROR] Block #{block.Index}: недійсний підпис транзакції {transaction.TransactionId} або підписант не є відправником.");
                    blockHasErrors = true;
                }

                if (!transactionIds.Add(transaction.TransactionId))
                {
                    Console.WriteLine($"[ERROR] Block #{block.Index}: повторний TransactionId '{transaction.TransactionId}'.");
                    blockHasErrors = true;
                }
            }

            if (!blockHasErrors)
                Console.WriteLine($"[OK] Block #{block.Index}: перевірку пройдено.");
            else
                isValid = false;
        }

        Console.WriteLine(isValid ? "RESULT: BLOCKCHAIN VALID" : "RESULT: BLOCKCHAIN INVALID");
        return isValid;
    }

    public void PrintReport(bool auditResult)
    {
        List<Transaction> allTransactions = Chain.SelectMany(b => b.Transactions).ToList();
        decimal totalAmount = allTransactions.Sum(t => t.Amount);

        var userOperations = allTransactions
            .SelectMany(t => new[] { t.FromUser, t.ToUser })
            .GroupBy(user => user)
            .Select(group => new { User = group.Key, Count = group.Count() })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.User)
            .FirstOrDefault();

        Console.WriteLine("\n========== AUDIT REPORT ==========");
        Console.WriteLine($"Кількість блоків: {Chain.Count}");
        Console.WriteLine($"Загальна кількість транзакцій: {allTransactions.Count}");
        Console.WriteLine($"Загальна сума переказів: {totalAmount:F2}");
        Console.WriteLine(userOperations == null
            ? "Найактивніший користувач: немає даних"
            : $"Найактивніший користувач: {userOperations.User} ({userOperations.Count} операцій)");
        Console.WriteLine($"Перевірка Blockchain: {(auditResult ? "VALID" : "INVALID")}");
        Console.WriteLine("==================================");
    }

    public void PrintBlock(Block block)
    {
        Console.WriteLine($"Block #{block.Index}");
        Console.WriteLine($"Data: {block.Data}");
        Console.WriteLine($"Author: {block.Author}");
        Console.WriteLine($"Timestamp: {block.Timestamp:yyyy-MM-dd HH:mm:ss} UTC");
        Console.WriteLine($"PreviousHash: {block.PreviousHash}");
        Console.WriteLine($"Hash: {block.Hash}");
        Console.WriteLine($"Nonce: {block.Nonce}");
        foreach (Transaction transaction in block.Transactions)
            Console.WriteLine($"  TX {transaction.TransactionId}: {transaction.FromUser} -> {transaction.ToUser}, {transaction.Amount:F2}{(transaction.IsCoinbase ? " [COINBASE]" : "")}");
        Console.WriteLine();
    }

    public void PrintChain()
    {
        foreach (Block block in Chain)
            PrintBlock(block);
    }
}

class MiningService
{
    public static void MineSingle(Block block, int difficulty)
    {
        string prefix = new string('0', difficulty);
        block.Nonce = 0;
        while (true)
        {
            string hash = HashingService.ComputeHash(block);
            if (hash.StartsWith(prefix))
            {
                block.Hash = hash;
                return;
            }
            block.Nonce++;
        }
    }

    public static void MineMulti(Block block, int difficulty, int threadCount)
    {
        string prefix = new string('0', difficulty);
        int found = 0;
        int resultNonce = 0;
        string resultHash = "";

        Parallel.For(0, threadCount, worker =>
        {
            // Використовуємо ті самі транзакції разом із підписами та відкритими ключами.
            Block candidate = new Block(block.Index, block.Data, block.Author, block.PreviousHash,
                block.Transactions.ToList());
            candidate.Timestamp = block.Timestamp;

            for (int nonce = worker; Volatile.Read(ref found) == 0; nonce += threadCount)
            {
                candidate.Nonce = nonce;
                string hash = HashingService.ComputeHash(candidate);
                if (hash.StartsWith(prefix))
                {
                    if (Interlocked.CompareExchange(ref found, 1, 0) == 0)
                    {
                        resultNonce = nonce;
                        resultHash = hash;
                    }
                    break;
                }
                if (nonce > int.MaxValue - threadCount) break;
            }
        });

        if (found == 0) throw new Exception("Hash was not found");
        block.Nonce = resultNonce;
        block.Hash = resultHash;
    }
}

class Program
{
    // Створює транзакцію та підписує її ключем саме того гаманця,
    // чия адреса записана як відправник.
    static Transaction CreateSignedTransaction(
        string id, Wallet sender, string receiverAddress, decimal amount)
    {
        Transaction transaction = new Transaction(id, sender.Address, receiverAddress, amount);
        transaction.Sign(sender);
        return transaction;
    }

    static void RunWalletSignatureTests()
    {
        using Wallet alice = new Wallet();
        using Wallet bob = new Wallet();

        Console.WriteLine("\n========== WALLET SIGNATURE TESTS ==========");
        Console.WriteLine($"Alice address: {alice.Address[..16]}...");
        Console.WriteLine($"Bob address:   {bob.Address[..16]}...");

        Transaction validAliceTransaction =
            CreateSignedTransaction("SIG001", alice, bob.Address, 100);
        Console.WriteLine($"[EXPECTED: VALID] Alice підписує власну транзакцію: {validAliceTransaction.VerifySignature()}");

        // У транзакції вказано Alice як відправника, але підпис створює Bob.
        Transaction forgedTransaction =
            new Transaction("SIG002", alice.Address, bob.Address, 200);
        forgedTransaction.Sign(bob);
        Console.WriteLine($"[EXPECTED: INVALID] Bob підписує транзакцію від Alice: {forgedTransaction.VerifySignature()}");

        Transaction changedTransaction =
            CreateSignedTransaction("SIG003", alice, bob.Address, 300);
        changedTransaction.Amount = 999;
        Console.WriteLine($"[EXPECTED: INVALID] Суму змінено після підпису: {changedTransaction.VerifySignature()}");
        Console.WriteLine("============================================\n");
    }

    static async Task Main()
    {
        RunWalletSignatureTests();

        using Wallet alice = new Wallet();
        using Wallet bob = new Wallet();
        using Wallet olena = new Wallet();
        using Wallet petro = new Wallet();
        using Wallet shop = new Wallet();
        using Wallet delivery = new Wallet();

        Blockchain blockchain = new Blockchain();

        // Кожна транзакція підписана закритим ключем гаманця-відправника.
        blockchain.AddBlock("Genesis", "System", new List<Transaction>
        {
            CreateSignedTransaction("TX001", alice, bob.Address, 1000),
            CreateSignedTransaction("TX002", alice, olena.Address, 1500)
        });
        blockchain.AddBlock("Переказ коштів", "Alice", new List<Transaction>
        {
            CreateSignedTransaction("TX003", bob, petro.Address, 500),
            CreateSignedTransaction("TX004", olena, alice.Address, 250)
        });
        blockchain.AddBlock("Покупка навушників", "Olena", new List<Transaction>
        {
            CreateSignedTransaction("TX005", petro, olena.Address, 1200),
            CreateSignedTransaction("TX006", alice, shop.Address, 800)
        });
        blockchain.AddBlock("Переказ коштів", "Petro", new List<Transaction>
        {
            CreateSignedTransaction("TX007", olena, petro.Address, 700),
            CreateSignedTransaction("TX008", petro, alice.Address, 300)
        });
        blockchain.AddBlock("Оплата доставки", "Alice", new List<Transaction>
        {
            CreateSignedTransaction("TX009", alice, delivery.Address, 150),
            CreateSignedTransaction("TX010", olena, delivery.Address, 100)
        });

        Console.WriteLine("=== BLOCKCHAIN ===");
        blockchain.PrintChain();

        bool firstAudit = blockchain.AuditBlockchain();
        blockchain.PrintReport(firstAudit);

        // Демонстрація підміни суми після створення підпису та блоку.
        Console.WriteLine("\n=== TAMPERING TEST ===");
        Console.WriteLine("Змінюємо Amount транзакції TX005 у блоці #2: 1200 -> 9999");
        blockchain.Chain[2].Transactions[0].Amount = 9999;

        bool secondAudit = blockchain.AuditBlockchain();
        blockchain.PrintReport(secondAudit);

        // Асинхронний майнінг зберігає попередню демонстрацію.
        Console.WriteLine("\n=== ASYNC MINING ===");
        await blockchain.AddBlockAsync("Async record", "Alice", 2);
        Console.WriteLine($"Block #{blockchain.Chain[^1].Index} mined.");

        // Консольне меню для перевірки кількості створених монет.
        while (true)
        {
            Console.WriteLine("\n========== BLOCKCHAIN MENU ==========");
            Console.WriteLine("1. Замайнити блок із винагородою 10 монет (майнер Bob)");
            Console.WriteLine("2. Звичайний переказ між Alice та Bob");
            Console.WriteLine("3. Статистика майнінгу");
            Console.WriteLine("4. Автоматична перевірка: 2 блоки по 10 монет + звичайний переказ");
            Console.WriteLine("0. Вихід");
            Console.Write("Ваш вибір: ");
            string? choice = Console.ReadLine();

            if (choice == "0") break;

            switch (choice)
            {
                case "1":
                    blockchain.AddMiningRewardBlock(bob.Address, 10m);
                    Console.WriteLine("Блок успішно замайнено. Винагорода Bob: 10 монет.");
                    break;

                case "2":
                    Console.Write("Введіть суму переказу: ");
                    if (decimal.TryParse(Console.ReadLine(), out decimal amount) && amount > 0)
                    {
                        Transaction transfer = CreateSignedTransaction($"TRANSFER-{Guid.NewGuid():N}", alice, bob.Address, amount);
                        blockchain.AddBlock("Звичайний переказ Alice -> Bob", "Alice", new List<Transaction> { transfer });
                        Console.WriteLine("Звичайний переказ додано до блоку. Coinbase-статистика не змінюється.");
                    }
                    else Console.WriteLine("Некоректна сума.");
                    break;

                case "3":
                    blockchain.PrintMiningStatistics();
                    break;

                case "4":
                    decimal before = blockchain.GetTotalMinedCoins();
                    blockchain.AddMiningRewardBlock(bob.Address, 10m);
                    blockchain.AddMiningRewardBlock(bob.Address, 10m);
                    decimal afterTwoBlocks = blockchain.GetTotalMinedCoins();
                    Console.WriteLine($"Після двох блоків: {afterTwoBlocks:F2} монет (приріст {afterTwoBlocks - before:F2}).");

                    decimal beforeTransfer = blockchain.GetTotalMinedCoins();
                    Transaction testTransfer = CreateSignedTransaction($"TEST-TRANSFER-{Guid.NewGuid():N}", alice, bob.Address, 1m);
                    blockchain.AddBlock("Тестовий звичайний переказ", "Alice", new List<Transaction> { testTransfer });
                    decimal afterTransfer = blockchain.GetTotalMinedCoins();
                    Console.WriteLine($"До звичайного переказу: {beforeTransfer:F2}; після: {afterTransfer:F2}.");
                    Console.WriteLine(afterTransfer == beforeTransfer
                        ? "[OK] Звичайний переказ не змінив кількість створених монет."
                        : "[ERROR] Статистика майнінгу змінилася!");
                    blockchain.PrintMiningStatistics();
                    break;

                default:
                    Console.WriteLine("Невідома команда. Спробуйте ще раз.");
                    break;
            }
        }
    }
}
