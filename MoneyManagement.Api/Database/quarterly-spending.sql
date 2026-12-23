-- Set the first day of a calendar quarter before running the report.
SET @quarter_start = DATE('2026-10-01');
SET @split_by_age = FALSE;
SET @minimum_accounts = 5;
SET @dataset = 'real'; -- Set to 'demo' to report on the seeded dataset.

WITH monthly_account_spending AS (
    SELECT
        DATE_FORMAT(entry.spent_on, '%Y-%m') AS report_month,
        profile.province,
        CASE WHEN @split_by_age THEN COALESCE(profile.age_band, 'not_provided') END AS report_age_band,
        JSON_UNQUOTE(JSON_EXTRACT(ledger.ledger, '$.settings.currency')) AS currency,
        ledger.user_id,
        SUM(entry.amount) AS account_spending
    FROM spending_profiles AS profile
    JOIN ledgers AS ledger ON ledger.user_id = profile.user_id
    LEFT JOIN demo_accounts AS demo ON demo.user_id = profile.user_id
    CROSS JOIN JSON_TABLE(ledger.ledger, '$.entries[*]' COLUMNS (
        spent_on DATE PATH '$.date' NULL ON EMPTY NULL ON ERROR,
        entry_kind INT PATH '$.kind' NULL ON EMPTY NULL ON ERROR,
        amount DECIMAL(22, 2) PATH '$.amount' NULL ON EMPTY NULL ON ERROR
    )) AS entry
    WHERE profile.province IS NOT NULL
        AND ((@dataset = 'real' AND demo.user_id IS NULL)
            OR (@dataset = 'demo' AND demo.user_id IS NOT NULL))
        AND DAYOFMONTH(@quarter_start) = 1
        AND MONTH(@quarter_start) IN (1, 4, 7, 10)
        AND entry.spent_on >= @quarter_start
        AND entry.spent_on < DATE_ADD(@quarter_start, INTERVAL 3 MONTH)
        AND entry.entry_kind = 0
        AND entry.amount > 0
        AND JSON_TYPE(JSON_EXTRACT(ledger.ledger, '$.settings.currency')) = 'STRING'
    GROUP BY report_month, profile.province, report_age_band, currency, ledger.user_id
)
SELECT
    report_month,
    province,
    report_age_band AS age_band,
    currency,
    COUNT(*) AS accounts_with_expenses,
    SUM(account_spending) AS total_spending,
    ROUND(AVG(account_spending), 2) AS average_spending_per_account
FROM monthly_account_spending
GROUP BY report_month, province, report_age_band, currency
HAVING COUNT(*) >= GREATEST(COALESCE(@minimum_accounts, 5), 1)
ORDER BY report_month, province, currency, age_band;
