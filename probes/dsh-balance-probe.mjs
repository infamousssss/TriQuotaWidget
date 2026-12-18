export const name = 'tri-quota-balance-probe';
export const inject = ['deepseekAccount'];

export function apply(ctx) {
  (async () => {
    try {
      const client = {
        version: '1.0.0',
        locale: 'zh-CN',
        timezoneOffsetSeconds: -new Date().getTimezoneOffset() * 60,
      };
      const result = await ctx.deepseekAccount.getBalance(client);
      const details = result?.value;
      const normal = Array.isArray(details) ? details : result?.normal_wallets ?? details?.normal_wallets;
      const bonus = [result?.bonusWallets, result?.bonus_wallets, details?.bonus_wallets]
        .find((items) => items !== undefined);
      const wallets = (items) => items.map(({ currency, balance }) => {
        const numeric = typeof balance === 'number' || (typeof balance === 'string'
          && /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:e[+-]?\d+)?$/i.test(balance.trim()));
        if (typeof currency !== 'string' || !currency.trim() || !numeric || !Number.isFinite(Number(balance))) {
          throw new Error('Invalid wallet');
        }
        return { currency, balance };
      });
      const payload = result?.status === 'ready'
        ? { status: 'ready', value: wallets(normal), bonusWallets: wallets(bonus === undefined ? [] : bonus) }
        : { status: 'error' };
      process.stdout.write(`__DSH_BALANCE_JSON__${JSON.stringify(payload)}\n`);
      process.exit(0);
    } catch {
      process.stdout.write(`__DSH_BALANCE_JSON__${JSON.stringify({ status: 'error' })}\n`);
      process.exit(1);
    }
  })();
}
