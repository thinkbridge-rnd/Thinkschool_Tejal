
# AI Reflection

Claude helped me identify the discount calculation logic as a good candidate for the Strategy Pattern. It correctly separated customer tier, order value, category, and coupon discounts into individual strategy classes. This makes the code easier to extend without changing the main OrderService.

One issue I caught during review was that the new OrderService constructor required discount strategies, but the existing unit tests still used the old constructor. I also had to register all four strategies in Program.cs to make dependency injection work correctly.

GitHub Copilot saved time by generating test methods for negative and zero order quantities. However, its first negative quantity test used a repository without a configured customer or product. I noticed this could cause the service to throw a customer-not-found exception before reaching quantity validation, so I corrected the test setup.

Copilot was useful for generating repetitive test code, while Claude helped with the larger refactoring structure. If I were debugging a production issue at 2 AM IST, I would reach for Claude first to help investigate the code and understand the possible cause. I would still verify every suggested change manually and run the relevant tests before applying it.

This exercise taught me that AI tools can speed up development, but reviewing generated code and understanding the application flow are still my responsibility.

I also reviewed whether the strategies needed asynchronous methods. Since the discount calculations use data already loaded into memory, keeping them synchronous was appropriate. I checked that database-related work remained outside the individual strategy classes. This helped avoid unnecessary complexity and kept each class focused on calculating its own discount.