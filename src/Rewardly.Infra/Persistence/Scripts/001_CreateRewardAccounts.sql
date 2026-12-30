CREATE TABLE RewardAccounts
(
    Id UNIQUEIDENTIFIER NOT NULL,
    UserId UNIQUEIDENTIFIER NOT NULL,
    Balance INT NOT NULL,
    Status INT NOT NULL,
    CreatedAt DATETIME2 NOT NULL,
    UpdatedAt DATETIME2 NOT NULL,

    CONSTRAINT PK_RewardAccounts
        PRIMARY KEY (Id)
);

CREATE UNIQUE INDEX UX_RewardAccounts_UserId
ON RewardAccounts (UserId);