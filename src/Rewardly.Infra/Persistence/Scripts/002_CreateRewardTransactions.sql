CREATE TABLE RewardTransactions
(
    Id UNIQUEIDENTIFIER NOT NULL,
    AccountId UNIQUEIDENTIFIER NOT NULL,
    Type INT NOT NULL,
    Points INT NOT NULL,
    OccurredAt DATETIME2 NOT NULL,

    CONSTRAINT PK_RewardTransactions
        PRIMARY KEY (Id),

    CONSTRAINT FK_RewardTransactions_RewardAccounts
        FOREIGN KEY (AccountId)
        REFERENCES RewardAccounts (Id)
);

CREATE INDEX IX_RewardTransactions_AccountId_OccurredAt
ON RewardTransactions (AccountId, OccurredAt DESC, Id DESC);