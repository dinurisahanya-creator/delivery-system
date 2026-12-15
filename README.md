# Online Delivery Management System (simple version)
React (Vite) + ASP.NET Core API + PostgreSQL

## Requirements
.NET 10 SDK, Node.js 22+, PostgreSQL

## Run
1. Set your PostgreSQL password in `backend/appsettings.json`. The database and tables are created on first run.
2. Terminal 1: `cd backend` then `dotnet run`
3. Terminal 2: `cd frontend` then `npm install` and `npm run dev`
4. Open http://localhost:5173

Admin login: admin@demo.com / Admin@123

## Test the flow
Register a store and add products > register a customer and order > store: Accept, Mark ready > rider: Pick up, Mark delivered.
Use a separate browser tab for each user.

If you change the models later, drop the `delivery` database and run again.
