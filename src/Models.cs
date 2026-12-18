using System;
using System.Collections.Generic;

namespace TriQuotaWidget
{
    public class QuotaBucket
    {
        public double RemainingPercent { get; set; }
        public double UsedPercent { get; set; }
        public string ResetAt { get; set; }
        public long? ResetInSeconds { get; set; }
        public string ResetInTextZh { get; set; }
        public string ResetInTextEn { get; set; }

        public QuotaBucket()
        {
            RemainingPercent = 0;
            UsedPercent = 0;
            ResetAt = null;
            ResetInSeconds = null;
            ResetInTextZh = null;
            ResetInTextEn = null;
        }
    }

    public class QuotaGroup
    {
        public string GroupName { get; set; }
        public QuotaBucket FiveHour { get; set; }
        public QuotaBucket Weekly { get; set; }

        public QuotaGroup()
        {
            GroupName = null;
            FiveHour = null;
            Weekly = null;
        }
    }

    public class AntigravityQuota
    {
        public bool Ok { get; set; }
        public string State { get; set; }
        public string Source { get; set; }
        public string Error { get; set; }
        public string ErrorCode { get; set; }
        public QuotaGroup Gemini { get; set; }
        public QuotaGroup ThirdParty { get; set; }

        public AntigravityQuota()
        {
            Ok = false;
            State = "error";
            Source = "none";
            Error = null;
            ErrorCode = null;
            Gemini = null;
            ThirdParty = null;
        }
    }

    public class CodexQuota
    {
        public bool Ok { get; set; }
        public string State { get; set; }
        public string Source { get; set; }
        public bool ProcessRunning { get; set; }
        public string PlanType { get; set; }
        public string SessionTimestamp { get; set; }
        public int ResetCreditsAvailable { get; set; }
        public string Error { get; set; }
        public string ErrorCode { get; set; }
        public QuotaBucket FiveHour { get; set; }
        public QuotaBucket Weekly { get; set; }

        public CodexQuota()
        {
            Ok = false;
            State = "error";
            Source = "none";
            ProcessRunning = false;
            PlanType = null;
            SessionTimestamp = null;
            ResetCreditsAvailable = 0;
            Error = null;
            ErrorCode = null;
            FiveHour = null;
            Weekly = null;
        }
    }

    public class WalletItem
    {
        public string Currency { get; set; }
        public double Balance { get; set; }

        public WalletItem()
        {
            Currency = null;
            Balance = 0;
        }
    }

    public class DeepSeekQuota
    {
        public bool Ok { get; set; }
        public string State { get; set; }
        public string Source { get; set; }
        public bool ProcessRunning { get; set; }
        public string PrimaryCurrency { get; set; }
        public double TotalBalance { get; set; }
        public double ToppedUpBalance { get; set; }
        public double BonusBalance { get; set; }
        public List<WalletItem> NormalWallets { get; set; }
        public List<WalletItem> BonusWallets { get; set; }
        public string Error { get; set; }
        public string ErrorCode { get; set; }

        public DeepSeekQuota()
        {
            Ok = false;
            State = "error";
            Source = "none";
            ProcessRunning = false;
            PrimaryCurrency = null;
            TotalBalance = 0;
            ToppedUpBalance = 0;
            BonusBalance = 0;
            NormalWallets = new List<WalletItem>();
            BonusWallets = new List<WalletItem>();
            Error = null;
            ErrorCode = null;
        }
    }

    public class CommandCodeQuota
    {
        public bool Ok { get; set; }
        public string State { get; set; }
        public string Source { get; set; }
        public string PlanId { get; set; }
        public string PlanName { get; set; }
        public string PlanStatus { get; set; }
        public double MonthlyCredits { get; set; }
        public double PurchasedCredits { get; set; }
        public double FreeCredits { get; set; }
        public bool HasCreditsInfo { get; set; }
        public int? DaysLeft { get; set; }
        public string CurrentPeriodEnd { get; set; }
        public QuotaBucket FiveHour { get; set; }
        public QuotaBucket Weekly { get; set; }
        public string Error { get; set; }
        public string ErrorCode { get; set; }

        public CommandCodeQuota()
        {
            Ok = false;
            State = "error";
            Source = "none";
            PlanId = null;
            PlanName = null;
            PlanStatus = null;
            MonthlyCredits = 0;
            PurchasedCredits = 0;
            FreeCredits = 0;
            HasCreditsInfo = false;
            DaysLeft = null;
            CurrentPeriodEnd = null;
            FiveHour = null;
            Weekly = null;
            Error = null;
            ErrorCode = null;
        }
    }

    public class TriQuotaSnapshot
    {
        public string FetchedAt { get; set; }
        public AntigravityQuota Antigravity { get; set; }
        public CodexQuota Codex { get; set; }
        public DeepSeekQuota DeepSeek { get; set; }
        public CommandCodeQuota CommandCode { get; set; }

        public TriQuotaSnapshot()
        {
            FetchedAt = null;
            Antigravity = null;
            Codex = null;
            DeepSeek = null;
            CommandCode = null;
        }
    }

    public class AppSettings
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool CompactMode { get; set; }
        public double Opacity { get; set; }
        public bool Topmost { get; set; }
        public string Language { get; set; }
        public bool AutoFollowAntigravity { get; set; }
        public bool QueryOnlyWhenRunning { get; set; }
        public bool AutoRefreshEnabled { get; set; }
        public bool AntigravityEnabled { get; set; }
        public bool CodexEnabled { get; set; }
        public bool DeepSeekEnabled { get; set; }
        public bool CommandCodeEnabled { get; set; }
        public int RefreshIntervalSeconds { get; set; }
        public bool ShowThirdPartyPool { get; set; }

        public AppSettings()
        {
            Left = 100;
            Top = 100;
            Width = 720;
            Height = 520;
            CompactMode = false;
            Opacity = 0.95;
            Topmost = true;
            Language = "zh";
            AutoFollowAntigravity = true;
            QueryOnlyWhenRunning = true;
            AutoRefreshEnabled = true;
            AntigravityEnabled = true;
            CodexEnabled = true;
            DeepSeekEnabled = true;
            CommandCodeEnabled = true;
            RefreshIntervalSeconds = 60;
            ShowThirdPartyPool = false;
        }
    }
}
