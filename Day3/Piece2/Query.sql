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
