var builder = DistributedApplication.CreateBuilder(args);

var userService = builder.AddDotnetProject("users-service", "../UsersService/UsersService.csproj");
builder.AddDotnetProject("orders-service", "../OrdersService/OrdersService.csproj")
    .WithReference(userService)
    .WaitFor(userService);

builder.Build().Run();