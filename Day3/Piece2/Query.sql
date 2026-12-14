-- Query to get the count of quotes per author and the most recent quote for each author, excluding deleted quotes

WITH Author_count AS
	(SELECT 
	Author,COUNT(*) as Quotes_count,IsDeleted
	FROM Quotes
    WHERE IsDeleted=0
	GROUP BY Author)
,	
	 Recent_Quotes AS(
	SELECT Author,Text,CreatedAt,
	ROW_NUMBER() OVER(
	PARTITION BY Author
	ORDER BY CreatedAt DESC
	)
	AS RowNum
	FROM Quotes)
	
	SELECT 
	Author_count.Author,Author_count.Quotes_count,
	Recent_Quotes.Text,Recent_Quotes.CreatedAt
	FROM Author_count LEFT JOIN  Recent_Quotes
	ON Author_count.Author=Recent_Quotes.Author
	AND Recent_Quotes.RowNum=1;

-- Query to get the running total of quotes per author

SELECT Author,Text,CreatedAt,
	COUNT(*) OVER(
		PARTITION BY Author
		ORDER BY CreatedAt
	) AS Running_total
 FROM Quotes;

WITH Author_history AS(
SELECT Author,CreatedAt,
		COUNT(*) OVER(
			PARTITION BY Author
			ORDER BY CreatedAt
		) AS Running_count,
		LAG(CreatedAt)OVER(
			PARTITION BY Author
			ORDER BY CreatedAt 
		)AS Prev_Quote_Date
		 FROM Quotes
	) 	
	
SELECT *,
    CAST(
        julianday(CreatedAt) -
        julianday(Prev_Quote_Date)
        AS INTEGER
    )  AS
GapsInDays
FROM Author_history;

-- ===== Set operations (Tag / Category columns, sample data in SetOperationsSampleData.sql) =====
-- Soft-deleted quotes (IsDeleted = 1) are ignored, as the API ignores them.

-- Q1 (EXCEPT): authors who have quotes but no tags
SELECT Author FROM Quotes WHERE IsDeleted = 0
EXCEPT
SELECT Author FROM Quotes WHERE IsDeleted = 0 AND Tag IS NOT NULL
ORDER BY Author;

-- Q2 (INTERSECT): authors with quotes in both the classic and modern categories
SELECT Author FROM Quotes WHERE IsDeleted = 0 AND Category = 'classic'
INTERSECT
SELECT Author FROM Quotes WHERE IsDeleted = 0 AND Category = 'modern'
ORDER BY Author;

-- Q3 (UNION): combined distinct tag list across classic and modern
SELECT DISTINCT Tag FROM Quotes WHERE IsDeleted = 0 AND Category = 'classic'
UNION
SELECT DISTINCT Tag FROM Quotes WHERE IsDeleted = 0 AND Category = 'modern'
ORDER BY Tag;
