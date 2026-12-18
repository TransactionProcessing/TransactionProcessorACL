using TransactionProcessing.UnionResults;
using System.Diagnostics.CodeAnalysis;
using TransactionProcessing.Pagination;
using TransactionProcessor.DataTransferObjects.Requests.Contract;
using TransactionProcessor.DataTransferObjects.Requests.Estate;
using TransactionProcessor.DataTransferObjects.Requests.Merchant;
using TransactionProcessor.DataTransferObjects.Requests.Operator;
using TransactionProcessor.DataTransferObjects.Requests.Transaction;
using TransactionProcessor.DataTransferObjects.Responses.Estate;
using TransactionProcessor.DataTransferObjects.Responses.Merchant;
using AssignOperatorRequest = TransactionProcessor.DataTransferObjects.Requests.Merchant.AssignOperatorRequest;

namespace TransactionProcessorACL.IntegrationTests.Shared{
    using DataTransferObjects;
    using Reqnroll;
    using SecurityService.DataTransferObjects;
    using SecurityService.IntegrationTesting.Helpers;
    using Shouldly;
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using TestHosts.DataTransferObjects.AgencyBanking;
    using TransactionProcessor.DataTransferObjects;
    using TransactionProcessor.IntegrationTesting.Helpers;
    using TransactionProcessor.IntegrationTests.Common;
    using static global::TransactionProcessorACL.IntegrationTests.Shared.ReqnrollExtensions;
    using ClientDetails = TransactionProcessor.IntegrationTests.Common.ClientDetails;
    
    /// <summary>
    /// 
    /// </summary>
    [Binding]
    [Scope(Tag = "shared")]
    public class SharedSteps{
        #region Fields

        private readonly ACLSteps AclSteps;

        private readonly TransactionProcessorSteps TransactionProcessorSteps;

        /// <summary>
        /// The scenario context
        /// </summary>
        private readonly ScenarioContext ScenarioContext;

        private readonly SecurityServiceSteps SecurityServiceSteps;

        /// <summary>
        /// The testing context
        /// </summary>
        private readonly TestingContext TestingContext;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="SharedSteps"/> class.
        /// </summary>
        /// <param name="scenarioContext">The scenario context.</param>
        /// <param name="testingContext">The testing context.</param>
        public SharedSteps(ScenarioContext scenarioContext,
                           TestingContext testingContext){
            this.ScenarioContext = scenarioContext;
            this.TestingContext = testingContext;
            this.SecurityServiceSteps = new SecurityServiceSteps(testingContext.DockerHelper.SecurityServiceClient, testingContext.DockerHelper.AccessToken);
            this.TransactionProcessorSteps = new TransactionProcessorSteps(testingContext.DockerHelper.TransactionProcessorClient, testingContext.DockerHelper.TestHostHttpClient, testingContext.DockerHelper.ProjectionManagementClient,
                testingContext.DockerHelper.AgencyBankingClient);
            this.AclSteps = new ACLSteps(testingContext.DockerHelper.HttpClient, this.TestingContext.DockerHelper.TransactionProcessorClient);
        }

        #endregion

        #region Methods

        [Given(@"I am logged in as ""([^""]*)"" with password ""([^""]*)"" for Estate ""([^""]*)"" with client ""([^""]*)""")]
        public async Task GivenIAmLoggedInAsWithPasswordForEstateWithClient(String username, String password, String estateName, String clientId){
            EstateDetails1 estateDetails = this.TestingContext.GetEstateDetails(estateName);
            ClientDetails clientDetails = this.TestingContext.GetClientDetails(clientId);

            Result<TokenResponse> tokenResponseResult = await this.TestingContext.DockerHelper.SecurityServiceClient
                                                    .GetToken(username, password, clientId, clientDetails.ClientSecret, CancellationToken.None).ConfigureAwait(false);
            tokenResponseResult.IsSuccess().ShouldBeTrue();
            estateDetails.AddVoucherRedemptionUserToken("Voucher", username, tokenResponseResult.Value.ShouldBeOfType<Success<TokenResponse>>().Value.AccessToken);
        }

        [Given(@"I am logged in as ""([^""]*)"" with password ""([^""]*)"" for Merchant ""([^""]*)"" for Estate ""([^""]*)"" with client ""([^""]*)""")]
        public async Task GivenIAmLoggedInAsWithPasswordForMerchantForEstateWithClient(String username,
                                                                                       String password,
                                                                                       String merchantName,
                                                                                       String estateName,
                                                                                       String clientId){
            EstateDetails1 estateDetails = this.TestingContext.GetEstateDetails(estateName);
            Guid merchantId = estateDetails.EstateDetails.GetMerchantId(merchantName);
            ClientDetails clientDetails = this.TestingContext.GetClientDetails(clientId);
            string? accessToken = null;
            await Retry.ForEventually(async () => {
                Result<TokenResponse> tokenResponseResult = await this.TestingContext.DockerHelper.SecurityServiceClient
                                                                                    .GetToken(username, password, clientId, clientDetails.ClientSecret, CancellationToken.None).ConfigureAwait(false);
                tokenResponseResult.IsSuccess().ShouldBeTrue($"Failed to get merchant user token for '{username}' using client '{clientId}': {tokenResponseResult.GetErrorMessage()}");
                accessToken = tokenResponseResult.Value.ShouldBeOfType<Success<TokenResponse>>().Value.AccessToken;
            });
            accessToken.ShouldNotBeNull();
            estateDetails.AddMerchantUserToken(merchantId, username, accessToken);
        }
        /// <summary>
        /// Givens the i am logged in as with password for merchant for estate with client.
        /// </summary>
        /// <param name="username">The username.</param>
        /// <param name="password">The password.</param>
        /// <param name="merchantName">Name of the merchant.</param>
        /// <param name="estateName">Name of the estate.</param>
        /// <param name="clientId">The client identifier.</param>
        //[Given(@"I am logged in as ""(.*)"" with password ""(.*)"" for Merchant ""(.*)"" for Estate ""(.*)"" with client ""(.*)""")]
        //public async Task GivenIAmLoggedInAsWithPasswordForMerchantForEstateWithClient(String username,
        //                                                                               String password,
        //                                                                               String merchantName,
        //                                                                               String estateName,
        //                                                                               String clientId)
        //{
        //    EstateDetails estateDetails = this.TestingContext.GetEstateDetails(estateName);
        //    ClientDetails clientDetails = this.TestingContext.GetClientDetails(clientId);

        //    TokenResponse tokenResponse = await this.TestingContext.DockerHelper.SecurityServiceClient
        //                                            .GetToken(username, password, clientId, clientDetails.ClientSecret, CancellationToken.None).ConfigureAwait(false);

        //    estateDetails.AddMerchantUserToken(merchantName, username, tokenResponse.AccessToken);
        //}

        /// <summary>
        /// Givens the i create a contract with the following values.
        /// </summary>
        /// <param name="table">The table.</param>
        [Given(@"I create a contract with the following values")]
        public async Task GivenICreateAContractWithTheFollowingValues(DataTable table){
            var estates = this.TestingContext.Estates.Select(e => e.EstateDetails).ToList();
            List<(EstateDetails, CreateContractRequest)> requests = table.Rows.ToCreateContractRequests(estates);
            List<TransactionProcessor.DataTransferObjects.Responses.Contract.ContractResponse> responses = await this.TransactionProcessorSteps.GivenICreateAContractWithTheFollowingValues(this.TestingContext.AccessToken, requests);
            foreach (TransactionProcessor.DataTransferObjects.Responses.Contract.ContractResponse contractResponse in responses)
            {
                var estate = this.TestingContext.Estates.Single(e => e.EstateDetails.EstateId == contractResponse.EstateId);
                estate.EstateDetails.AddContract(contractResponse.ContractId, contractResponse.Description, contractResponse.OperatorId);
            }
        }

        [Given(@"I create the following api scopes")]
        public async Task GivenICreateTheFollowingApiScopes(DataTable table){
            List<CreateApiScopeRequest> requests = table.Rows.ToCreateApiScopeRequests();
            await this.SecurityServiceSteps.GivenICreateTheFollowingApiScopes(requests);
        }

        /// <summary>
        /// Givens the i have assigned the following devices to the merchants.
        /// </summary>
        /// <param name="table">The table.</param>
        [Given(@"I have assigned the following devices to the merchants")]
        public async Task GivenIHaveAssignedTheFollowingDevicesToTheMerchants(DataTable table){
            List<EstateDetails> estates = this.TestingContext.Estates.Select(e => e.EstateDetails).ToList();
            List<(EstateDetails, Guid, AddMerchantDeviceRequest)> requests = table.Rows.ToAddMerchantDeviceRequests(estates);

            List<(EstateDetails, TransactionProcessor.DataTransferObjects.Responses.Merchant.MerchantResponse, String)> results = await this.TransactionProcessorSteps.GivenIHaveAssignedTheFollowingDevicesToTheMerchants(this.TestingContext.AccessToken, requests);
            foreach ((EstateDetails, TransactionProcessor.DataTransferObjects.Responses.Merchant.MerchantResponse, String) result in results){
                this.TestingContext.Logger.LogInformation($"Device {result.Item3} assigned to Merchant {result.Item2.MerchantName} Estate {result.Item1.EstateName}");
            }
        }

        [When(@"I add the following contracts to the following merchants")]
        public async Task WhenIAddTheFollowingContractsToTheFollowingMerchants(DataTable table){
            List<EstateDetails> estates = this.TestingContext.Estates.Select(e => e.EstateDetails).ToList();
            List<(EstateDetails, Guid, Guid)> requests = table.Rows.ToAddContractToMerchantRequests(estates);
            await this.TransactionProcessorSteps.WhenIAddTheFollowingContractsToTheFollowingMerchants(this.TestingContext.AccessToken, requests);
        }


        /// <summary>
        /// Givens the i have a token to access the estate management and transaction processor acl resources.
        /// </summary>
        /// <param name="table">The table.</param>
        [Given(@"I have a token to access the estate management and transaction processor acl resources")]
        public async Task GivenIHaveATokenToAccessTheEstateManagementAndTransactionProcessorAclResources(DataTable table){
            DataTableRow firstRow = table.Rows.First();
            String clientId = ReqnrollTableHelper.GetStringRowValue(firstRow, "ClientId");
            ClientDetails clientDetails = this.TestingContext.GetClientDetails(clientId);

            this.TestingContext.AccessToken = await this.SecurityServiceSteps.GetClientToken(clientDetails.ClientId, clientDetails.ClientSecret, CancellationToken.None);
        }

        private async Task<Decimal> GetMerchantBalance(Guid merchantId)
        {
            MerchantBalanceProjectionState1 balanceState = await this.TestingContext.DockerHelper.ProjectionManagementClient.GetStateAsync<MerchantBalanceProjectionState1>("MerchantBalanceProjection", $"MerchantBalance-{merchantId:N}");
            return balanceState.merchant.balance;
        }

        /// <summary>
        /// Givens the i make the following manual merchant deposits.
        /// </summary>
        /// <param name="table">The table.</param>
        [Given(@"I make the following manual merchant deposits")]
        public async Task GivenIMakeTheFollowingManualMerchantDeposits(DataTable table){
            var estates = this.TestingContext.Estates.Select(e => e.EstateDetails).ToList();
            List<(EstateDetails, Guid, MakeMerchantDepositRequest)> requests = table.Rows.ToMakeMerchantDepositRequest(estates);

            foreach ((EstateDetails, Guid, MakeMerchantDepositRequest) request in requests){
                Decimal previousMerchantBalance = await this.GetMerchantBalance(request.Item2);

                await this.TransactionProcessorSteps.GivenIMakeTheFollowingManualMerchantDeposits(this.TestingContext.AccessToken, request);

                await Retry.ForEventually(async () => {
                    Decimal currentMerchantBalance = await this.GetMerchantBalance(request.Item2);

                    currentMerchantBalance.ShouldBe(previousMerchantBalance + request.Item3.Amount);

                    this.TestingContext.Logger.LogInformation($"Deposit Reference {request.Item3.Reference} made for Merchant Id {request.Item2}");
                                });
            }
        }

        [Given(@"the following api resources exist")]
        public async Task GivenTheFollowingApiResourcesExist(DataTable table){
            List<CreateApiResourceRequest> requests = table.Rows.ToCreateApiResourceRequests();
            await this.SecurityServiceSteps.GivenTheFollowingApiResourcesExist(requests);
        }

        /// <summary>
        /// Givens the following clients exist.
        /// </summary>
        /// <param name="table">The table.</param>
        [Given(@"the following clients exist")]
        public async Task GivenTheFollowingClientsExist(DataTable table){
            List<CreateClientRequest> requests = table.Rows.ToCreateClientRequests();
            List<(String clientId, String secret, List<String> allowedGrantTypes)> results = await this.SecurityServiceSteps.GivenTheFollowingClientsExist(requests);

            foreach ((String clientId, String secret, List<String> allowedGrantTypes) result in results){
                this.TestingContext.AddClientDetails(result.clientId, result.secret, String.Join(",", result.allowedGrantTypes));
            }
        }

        /// <summary>
        /// Givens the following security roles exist.
        /// </summary>
        /// <param name="table">The table.</param>
        [Given(@"the following security roles exist")]
        public async Task GivenTheFollowingSecurityRolesExist(DataTable table){
            List<CreateRoleRequest> requests = table.Rows.ToCreateRoleRequests();
            await this.SecurityServiceSteps.GivenICreateTheFollowingRoles(requests, CancellationToken.None);
        }

        /// <summary>
        /// Thens the reconciliation response should contain the following information.
        /// </summary>
        /// <param name="table">The table.</param>
        [Then(@"the reconciliation response should contain the following information")]
        public void ThenReconciliationResponseShouldContainTheFollowingInformation(DataTable table){
            List<ReqnrollExtensions.ExpectedReconciliationResponse> expectedResponses = table.Rows.ToExpectedReconciliationResponseDetails(this.TestingContext.Estates);
            this.AclSteps.ThenReconciliationResponseShouldContainTheFollowingInformation(expectedResponses, this.TestingContext.Estates);
        }

        /// <summary>
        /// Thens the transaction response should contain the following information.
        /// </summary>
        /// <param name="table">The table.</param>
        [Then(@"the logon transaction response should contain the following information")]
        public void ThenTheLogonTransactionResponseShouldContainTheFollowingInformation(DataTable table){
            List<ReqnrollExtensions.ExpectedTransactionResponse> expectedResponses = table.Rows.ToExpectedTransactionResponseDetails(this.TestingContext.Estates);
            this.AclSteps.ThenTheLogonTransactionResponseShouldContainTheFollowingInformation(expectedResponses, this.TestingContext.Estates);
        }

        [Then(@"the sale transaction response should contain the following information")]
        public void ThenTheSaleTransactionResponseShouldContainTheFollowingInformation(DataTable table){
            List<ReqnrollExtensions.ExpectedTransactionResponse> expectedResponses = table.Rows.ToExpectedTransactionResponseDetails(this.TestingContext.Estates);
            this.AclSteps.ThenTheSaleTransactionResponseShouldContainTheFollowingInformation(expectedResponses, this.TestingContext.Estates);
        }

        /// <summary>
        /// Whens the i add the following transaction fees.
        /// </summary>
        /// <param name="table">The table.</param>
        [When(@"I add the following Transaction Fees")]
        public async Task WhenIAddTheFollowingTransactionFees(DataTable table){
            var estates = this.TestingContext.Estates.Select(e => e.EstateDetails).ToList();
            List<(EstateDetails, TransactionProcessor.IntegrationTesting.Helpers.Contract, TransactionProcessor.IntegrationTesting.Helpers.Product, AddTransactionFeeForProductToContractRequest)> requests = table.Rows.ToAddTransactionFeeForProductToContractRequests(estates);
            await this.TransactionProcessorSteps.WhenIAddTheFollowingTransactionFees(this.TestingContext.AccessToken, requests);
        }

        /// <summary>
        /// Whens the i assign the following operator to the merchants.
        /// </summary>
        /// <param name="table">The table.</param>
        [Given(@"I have assigned the following  operator to the merchants")]
        [When(@"I assign the following  operator to the merchants")]
        public async Task WhenIAssignTheFollowingOperatorToTheMerchants(DataTable table){
            List<EstateDetails> estates = this.TestingContext.Estates.Select(e => e.EstateDetails).ToList();
            List<(EstateDetails, Guid, AssignOperatorRequest)> requests = table.Rows.ToAssignOperatorRequests(estates);

            List<(EstateDetails, TransactionProcessor.DataTransferObjects.Responses.Merchant.MerchantOperatorResponse)> results = await this.TransactionProcessorSteps.WhenIAssignTheFollowingOperatorToTheMerchants(this.TestingContext.AccessToken, requests);

            foreach ((EstateDetails, TransactionProcessor.DataTransferObjects.Responses.Merchant.MerchantOperatorResponse) result in results){
                this.TestingContext.Logger.LogInformation($"Operator {result.Item2.Name} assigned to Estate {result.Item1.EstateName}");
            }
        }

        /// <summary>
        /// Whens the i create the following estates.
        /// </summary>
        /// <param name="table">The table.</param>
        [Given(@"I have created the following estates")]
        [When(@"I create the following estates")]
        public async Task WhenICreateTheFollowingEstates(DataTable table){
            List<CreateEstateRequest> requests = table.Rows.ToCreateEstateRequests();
            
            List<EstateResponse> verifiedEstates = await this.TransactionProcessorSteps.WhenICreateTheFollowingEstatesX(this.TestingContext.AccessToken, requests);

            foreach (EstateResponse verifiedEstate in verifiedEstates){
                this.TestingContext.AddEstateDetails(verifiedEstate.EstateId, verifiedEstate.EstateName, verifiedEstate.EstateReference);
                this.TestingContext.Logger.LogInformation($"Estate {verifiedEstate.EstateName} created with Id {verifiedEstate.EstateId}");
            }
        }

        /// <summary>
        /// Whens the i create the following merchants.
        /// </summary>
        /// <param name="table">The table.</param>
        [Given("I create the following merchants")]
        [When(@"I create the following merchants")]
        public async Task WhenICreateTheFollowingMerchants(DataTable table){
            List<EstateDetails> estates = this.TestingContext.Estates.Select(e => e.EstateDetails).ToList();
            List<(EstateDetails estate, CreateMerchantRequest, Boolean EnableAgencyBanking)> requests = table.Rows.ToCreateMerchantRequests(estates);
            Dictionary<Guid, MerchantResponse> verifiedMerchants =
                await this.TransactionProcessorSteps.WhenICreateTheFollowingMerchants(this.TestingContext.AccessToken, requests);

            foreach (KeyValuePair<Guid, MerchantResponse> verifiedMerchant in verifiedMerchants){
                EstateDetails1 estateDetails = this.TestingContext.GetEstateDetails(verifiedMerchant.Value.EstateId);
                estateDetails.EstateDetails.AddMerchant(verifiedMerchant.Value);
                estateDetails.AddMerchantReportingId(verifiedMerchant.Key, verifiedMerchant.Value.MerchantReportingId);
                this.TestingContext.Logger.LogInformation($"Merchant {verifiedMerchant.Value.MerchantName} created with Id {verifiedMerchant.Key} for Estate {estateDetails.EstateDetails.EstateName}");
            }
        }

        /// <summary>
        /// Whens the i create the following operators.
        /// </summary>
        /// <param name="table">The table.</param>
        [Given(@"I have created the following operators")]
        [When(@"I create the following operators")]
        public async Task WhenICreateTheFollowingOperators(DataTable table){
            var estates = this.TestingContext.Estates.Select(e => e.EstateDetails).ToList();
            List<(EstateDetails estate, CreateOperatorRequest request)> requests = table.Rows.ToCreateOperatorRequests(estates);
            List<(EstateDetails estate, CreateOperatorRequest request)> newRequests = new();
            foreach ((EstateDetails estate, CreateOperatorRequest request) r in requests) {
                newRequests.Add((r.estate, new CreateOperatorRequest {
                    Name = r.request.Name, RequireCustomMerchantNumber = r.request.RequireCustomMerchantNumber, RequireCustomTerminalNumber = r.request.RequireCustomTerminalNumber,
                }));
            }

            List<(Guid, EstateOperatorResponse)> results = await this.TransactionProcessorSteps.WhenICreateTheFollowingOperators(this.TestingContext.AccessToken, newRequests);

            foreach ((Guid, EstateOperatorResponse) result in results){
                this.TestingContext.Logger.LogInformation($"Operator {result.Item2.Name} created with Id {result.Item2.OperatorId} for Estate {result.Item1}");
            }
        }

        [Given("I have assigned the following operators to the estates")]
        public async Task GivenIHaveAssignedTheFollowingOperatorsToTheEstates(DataTable dataTable)
        {
            List<(EstateDetails estate, TransactionProcessor.DataTransferObjects.Requests.Estate.AssignOperatorRequest request)> requests = dataTable.Rows.ToAssignOperatorToEstateRequests(this.TestingContext.Estates.Select(e => e.EstateDetails).ToList());

            await this.TransactionProcessorSteps.GivenIHaveAssignedTheFollowingOperatorsToTheEstates(this.TestingContext.AccessToken, requests);

            // TODO Verify
        }

        /// <summary>
        /// Whens the i create the following products.
        /// </summary>
        /// <param name="table">The table.</param>
        [When(@"I create the following Products")]
        public async Task WhenICreateTheFollowingProducts(DataTable table){
            var estates = this.TestingContext.Estates.Select(e => e.EstateDetails).ToList();
            List<(EstateDetails, TransactionProcessor.IntegrationTesting.Helpers.Contract, AddProductToContractRequest)> requests = table.Rows.ToAddProductToContractRequest(estates);
            await this.TransactionProcessorSteps.WhenICreateTheFollowingProducts(this.TestingContext.AccessToken, requests);
        }

        /// <summary>
        /// Whens the i create the following security users.
        /// </summary>
        /// <param name="table">The table.</param>
        [When(@"I create the following security users")]
        [Given("I have created the following security users")]
        public async Task WhenICreateTheFollowingSecurityUsers(DataTable table){
            var estates = this.TestingContext.Estates.Select(e => e.EstateDetails).ToList();
            List<CreateNewUserRequest> createUserRequests = table.Rows.ToCreateNewUserRequests(estates);
            await this.TransactionProcessorSteps.WhenICreateTheFollowingSecurityUsers(this.TestingContext.AccessToken, createUserRequests, estates);

            foreach (CreateNewUserRequest request in createUserRequests)
            {
                await Retry.ForEventually(async () => {
                    Result<PagedResponse<UserResponse>> usersResult =
                        await this.TestingContext.DockerHelper.SecurityServiceClient.GetUsers(
                            this.TestingContext.DockerHelper.AccessToken,
                            request.EmailAddress,
                            CancellationToken.None);

                    usersResult.IsSuccess().ShouldBeTrue(usersResult.GetErrorMessage());
                    PagedResponse<UserResponse> pagedResult = usersResult.Value as PagedResponse<UserResponse>;
                    UserResponse user = pagedResult.Items.ShouldBeOfType<Success<List<UserResponse>>>().Value.ShouldHaveSingleItem();
                    user.EmailAddress.ShouldBe(request.EmailAddress);
                    user.GivenName.ShouldBe(request.GivenName);
                    user.MiddleName.ShouldBe(request.MiddleName);
                    user.FamilyName.ShouldBe(request.FamilyName);
                });
            }
        }

        [Given(@"I have created the following security users for voucher redemption")]
        public async Task GivenIHaveCreatedTheFollowingSecurityUsersForVoucherRedemption(DataTable table){
            List<CreateUserRequest> createUserRequests = table.Rows.ToAclCreateUserRequests(this.TestingContext.Estates);
            await this.SecurityServiceSteps.GivenICreateTheFollowingUsers(createUserRequests, CancellationToken.None);
        }
        
        /// <summary>
        /// Whens the i perform the following reconciliations.
        /// </summary>
        /// <param name="table">The table.</param>
        [When(@"I perform the following reconciliations")]
        public async Task WhenIPerformTheFollowingReconciliations(DataTable table){
            var estates = this.TestingContext.Estates.Select(e => e.EstateDetails).ToList();
            List<(EstateDetails, Guid, String, TransactionRequest)> serialisedMessages = table.Rows.ToTransactionRequests(estates);
            List<(EstateDetails, String, Guid, String, ReconciliationRequestMessage)> requestMessages = ReqnrollExtensions.ToACLSerialisedMessages<ReconciliationRequestMessage>(SharedSteps.ApplicationVersion,
                                                                                                                                                serialisedMessages,
                                                                                                                                                this.TestingContext.Estates);

            foreach ((EstateDetails, String, Guid, String, ReconciliationRequestMessage) transactionRequestMessage in requestMessages){
                await this.AclSteps.SendAclReconciliationRequestMessage(transactionRequestMessage, CancellationToken.None);
            }
        }

        /// <summary>
        /// Whens the i perform the following transactions.
        /// </summary>
        /// <param name="table">The table.</param>
        [When(@"I perform the following transactions")]
        public async Task WhenIPerformTheFollowingTransactions(DataTable table){
            var estates = this.TestingContext.Estates.Select(e => e.EstateDetails).ToList();
            List<(EstateDetails, Guid, String, TransactionRequest)> serialisedMessages = table.Rows.ToTransactionRequests(estates);

            List<(EstateDetails, String, Guid, String, SaleTransactionRequestMessage)> requestMessages = ReqnrollExtensions.ToACLSerialisedMessages<SaleTransactionRequestMessage>(SharedSteps.ApplicationVersion,
                                                                                                                                                serialisedMessages,
                                                                                                                                                this.TestingContext.Estates);

            foreach ((EstateDetails, String, Guid, String, SaleTransactionRequestMessage) transactionRequestMessage in requestMessages){
                await this.AclSteps.SendAclSaleRequestMessage(transactionRequestMessage, CancellationToken.None);
            }
        }

        [When(@"I perform the following logon transactions")]
        public async Task WhenIPerformTheFollowingLogonTransactions(DataTable table)
        {
            var estates = this.TestingContext.Estates.Select(e => e.EstateDetails).ToList();
            List<(EstateDetails, Guid, String, TransactionRequest)> serialisedMessages = table.Rows.ToTransactionRequests(estates);

            List<(EstateDetails, String, Guid, String, LogonTransactionRequestMessage)> requestMessages = ReqnrollExtensions.ToACLSerialisedMessages<LogonTransactionRequestMessage>(SharedSteps.ApplicationVersion,
                serialisedMessages,
                this.TestingContext.Estates);

            foreach ((EstateDetails, String, Guid, String, LogonTransactionRequestMessage) transactionRequestMessage in requestMessages)
            {
                await this.AclSteps.SendAclLogonRequestMessage(transactionRequestMessage, CancellationToken.None);
            }
        }

        [When(@"I redeem the voucher for Estate '([^']*)' and Merchant '([^']*)' transaction number (.*) the voucher balance will be (.*)")]
        public async Task WhenIRedeemTheVoucherForEstateAndMerchantTransactionNumberTheVoucherBalanceWillBe(String estateName, String merchantName, Int32 transactionNumber, Int32 balance){
            await this.AclSteps.WhenIRedeemTheVoucherForEstateAndMerchantTransactionNumberTheVoucherBalanceWillBe(this.TestingContext.AccessToken, estateName, merchantName, transactionNumber, balance, this.TestingContext.Estates);
        }
        [When("I get the merchant information for Merchant {string} for Estate {string} the response should contain the following information")]
        //[When("I get the merchant information for Merchant '([^']*)' for Estate '([^']*)' the response should contain the following information")]
        public async Task WhenIGetTheMerchantInformationForMerchantForEstateTheResponseShouldContainTheFollowingInformation(string merchantName,
                                                                                                                            string estateName,
                                                                                                                            DataTable dataTable) {
            ReqnrollExtensions.ExpectedMerchantResponse expectedMerchantResponse = dataTable.Rows[0].ToExpectedMerchantResponse();

            await this.AclSteps.WhenIGetTheMerchantInformationForMerchantForEstateTheResponseShouldContainTheFollowingInformation(estateName, merchantName, this.TestingContext.Estates, expectedMerchantResponse);
        }

        [When("I get the merchant contract information for Merchant {string} for Estate {string} the response should contain the following information")]
        public async Task WhenIGetTheMerchantContractInformationForMerchantForEstateTheResponseShouldContainTheFollowingInformation(string merchantName,
                                                                                                                              string estateName,
                                                                                                                              DataTable dataTable)
        {
            List<ReqnrollExtensions.ExpectedMerchantContractResponse> expectedMerchantContractResponses = new List<ReqnrollExtensions.ExpectedMerchantContractResponse>();
            foreach (DataTableRow dataTableRow in dataTable.Rows)
            {
                ExpectedMerchantContractResponse expectedMerchantContractResponse = dataTableRow.ToExpectedMerchantContractResponse();
                expectedMerchantContractResponses.Add(expectedMerchantContractResponse);
            }

            await this.AclSteps.WhenIGetTheMerchantContractInformationForMerchantForEstateTheResponseShouldContainTheFollowingInformation(estateName, merchantName, this.TestingContext.Estates, expectedMerchantContractResponses);
        }

        [When("I get the merchant daily performance summary for Merchant {string} for Estate {string}")]
        public async Task WhenIGetTheMerchantDailyPerformanceSummaryForMerchantForEstate(string merchantName,
                                                                                         string estateName)
        {
            await this.AclSteps.WhenIGetTheMerchantDailyPerformanceSummaryForMerchantForEstate(estateName,
                                                                                               merchantName,
                                                                                               this.TestingContext.Estates,
                                                                                               CancellationToken.None);
        }

        [Then("the merchant daily performance summary response should contain at least one metric and the sale amount {decimal}")]
        public void ThenTheMerchantDailyPerformanceSummaryResponseShouldContainAtLeastOneMetricAndTheSaleAmount(decimal saleAmount)
        {
            this.AclSteps.ThenTheMerchantDailyPerformanceSummaryResponseShouldContainAtLeastOneMetricAndTheSaleAmount(saleAmount);
        }

        [When("I get the merchant transaction mix summary for Merchant {string} for Estate {string}")]
        public async Task WhenIGetTheMerchantTransactionMixSummaryForMerchantForEstate(string merchantName,
                                                                                       string estateName)
        {
            await this.AclSteps.WhenIGetTheMerchantTransactionMixSummaryForMerchantForEstate(estateName,
                                                                                              merchantName,
                                                                                              this.TestingContext.Estates,
                                                                                              CancellationToken.None);
        }

        [Then("the merchant transaction mix summary response should contain at least one item and the sale amount {decimal}")]
        public void ThenTheMerchantTransactionMixSummaryResponseShouldContainAtLeastOneItemAndTheSaleAmount(decimal saleAmount)
        {
            this.AclSteps.ThenTheMerchantTransactionMixSummaryResponseShouldContainAtLeastOneItemAndTheSaleAmount(saleAmount);
        }

        [When("I get the recent activity receipt search for Merchant {string} for Estate {string} page {int} size {int} expecting total count {int}")]
        public async Task WhenIGetTheRecentActivityReceiptSearchForMerchantForEstatePageSize(string merchantName,
                                                                                            string estateName,
                                                                                            int pageNumber,
                                                                                            int pageSize,
                                                                                            int expectedTotalCount)
        {
            await this.AclSteps.WhenIGetTheRecentActivityReceiptSearchForMerchantForEstate(estateName,
                                                                                           merchantName,
                                                                                           pageNumber,
                                                                                           pageSize,
                                                                                           expectedTotalCount,
                                                                                           this.TestingContext.Estates,
                                                                                           CancellationToken.None);
        }

        [Then("the recent activity receipt search response for page {int} should contain {int} items and total count {int}")]
        public void ThenTheRecentActivityReceiptSearchResponseForPageShouldContainItemsAndTotalCount(int pageNumber,
                                                                                                    int expectedCount,
                                                                                                    int expectedTotalCount)
        {
            this.AclSteps.ThenTheRecentActivityReceiptSearchResponseShouldContainPageWithCountAndDescendingDates(pageNumber,
                                                                                                                 expectedCount,
                                                                                                                 expectedTotalCount);
        }

        [Given(@"the following bills are available at the PataPawa PostPaid Host")]
        public async Task GivenTheFollowingBillsAreAvailableAtThePataPawaPostPaidHost(DataTable table)
        {
            List<TransactionProcessor.IntegrationTesting.Helpers.ReqnrollExtensions.PataPawaBill> bills = table.Rows.ToPataPawaBills();
            await this.TransactionProcessorSteps.GivenTheFollowingBillsAreAvailableAtThePataPawaPostPaidHost(bills);
        }

        [Given(@"the following users are available at the PataPawa PrePay Host")]
        public async Task GivenTheFollowingUsersAreAvailableAtThePataPawaPrePayHost(DataTable table)
        {
            List<TransactionProcessor.IntegrationTesting.Helpers.ReqnrollExtensions.PataPawaUser> users = table.Rows.ToPataPawaUsers();
            await this.TransactionProcessorSteps.GivenTheFollowingUsersAreAvailableAtThePataPawaPrePaidHost(users);
        }

        [Given(@"the following meters are available at the PataPawa PrePay Host")]
        public async Task GivenTheFollowingMetersAreAvailableAtThePataPawaPrePayHost(DataTable table)
        {
            List<TransactionProcessor.IntegrationTesting.Helpers.ReqnrollExtensions.PataPawaMeter> meters = table.Rows.ToPataPawaMeters();
            await this.TransactionProcessorSteps.GivenTheFollowingMetersAreAvailableAtThePataPawaPrePaidHost(meters);
        }

        [Given("I initialise the Agency Banking Host")]
        public async Task GivenIInitialiseTheAgencyBankingHost()
        {
            SystemInitializationRequest request = new()
            {
                DefaultCurrency = "KES",
                InstitutionCode = "BANK001",
                InstitutionName = "Enterprise Bank",
                Timezone = "Africa/Nairobi",
                SettlementMode = "NET"
            };
            var result = await this.TestingContext.DockerHelper.AgencyBankingClient.InitializeSystem(request, CancellationToken.None);
            result.IsSuccess().ShouldBeTrue("Error initializing Agency Banking Host");

            await Retry.ForEventually(async () => {
                Result<SystemConfigurationDto> configurationResult =
                    await this.TestingContext.DockerHelper.AgencyBankingClient.GetSystemConfiguration(CancellationToken.None);
                configurationResult.IsSuccess().ShouldBeTrue(configurationResult.GetErrorMessage());
                AgencyBankingAssertions.VerifySystemConfiguration(configurationResult.Value.ShouldBeOfType<Success<SystemConfigurationDto>>().Value, request);
            });
        }

        [Given("I create the following accounts")]
        public async Task GivenICreateTheFollowingAccounts(DataTable dataTable)
        {
            foreach (DataTableRow dataTableRow in dataTable.Rows)
            {

                CreateGlAccountRequest request = new()
                {
                    Currency = ReqnrollTableHelper.GetStringRowValue(dataTableRow, "Currency"),
                    GlCode = ReqnrollTableHelper.GetStringRowValue(dataTableRow, "Code"),
                    GlName = ReqnrollTableHelper.GetStringRowValue(dataTableRow, "Name"),
                    GlType = ReqnrollTableHelper.GetStringRowValue(dataTableRow, "Type")
                };
                Result result = await this.TestingContext.DockerHelper.AgencyBankingClient.CreateGlAccount(request, CancellationToken.None);
                result.IsSuccess().ShouldBeTrue($"Error creating GL account {request.GlCode}");

                await Retry.ForEventually(async () => {
                    Result<GlAccountResponse> accountResult =
                        await this.TestingContext.DockerHelper.AgencyBankingClient.GetGlAccountByCode(request.GlCode, CancellationToken.None);
                    accountResult.IsSuccess().ShouldBeTrue(accountResult.GetErrorMessage());
                    AgencyBankingAssertions.VerifyGlAccount(accountResult.Value.ShouldBeOfType<Success<GlAccountResponse>>().Value, request);
                });
            }
        }

        [Given("I create the following customers")]
        public async Task GivenICreateTheFollowingCustomers(DataTable dataTable)
        {
            foreach (DataTableRow dataTableRow in dataTable.Rows)
            {
                //| CustomerId | FullName | PhoneNumber | NationalId | AccountNumber |
                CreateCustomerRequest request = new CreateCustomerRequest
                {
                    AccountNumber = ReqnrollTableHelper.GetStringRowValue(dataTableRow, "AccountNumber"),
                    CustomerId = ReqnrollTableHelper.GetStringRowValue(dataTableRow, "CustomerId"),
                    FullName = ReqnrollTableHelper.GetStringRowValue(dataTableRow, "FullName"),
                    PhoneNumber = ReqnrollTableHelper.GetStringRowValue(dataTableRow, "PhoneNumber"),
                    NationalId = ReqnrollTableHelper.GetStringRowValue(dataTableRow, "NationalId")
                };
                Result result = await this.TestingContext.DockerHelper.AgencyBankingClient.CreateCustomer(request, CancellationToken.None);
                result.IsSuccess().ShouldBeTrue($"Error creating customer {request.AccountNumber}");

                await Retry.ForEventually(async () => {
                    Result<CustomerResponse> customerResult =
                        await this.TestingContext.DockerHelper.AgencyBankingClient.GetCustomerByAccountNumber(request.AccountNumber, CancellationToken.None);
                    customerResult.IsSuccess().ShouldBeTrue(customerResult.GetErrorMessage());
                    AgencyBankingAssertions.VerifyCustomer(customerResult.Value.ShouldBeOfType<Success<CustomerResponse>>().Value, request);
                });
            }
        }

        [Given("I create the settlement account")]
        public async Task GivenICreateTheSettlementAccount(DataTable dataTable)
        {
            foreach (DataTableRow dataTableRow in dataTable.Rows)
            {
                CreateSettlementAccountRequest request = new()
                {
                    AccountNumber = ReqnrollTableHelper.GetStringRowValue(dataTableRow, "AccountNumber"),
                    AccountName = ReqnrollTableHelper.GetStringRowValue(dataTableRow, "AccountName"),
                    BankCode = ReqnrollTableHelper.GetStringRowValue(dataTableRow, "BankCode"),
                    Currency = ReqnrollTableHelper.GetStringRowValue(dataTableRow, "Currency")
                };
                Result result = await this.TestingContext.DockerHelper.AgencyBankingClient.CreateSettlementAccount(request, CancellationToken.None);
                result.IsSuccess().ShouldBeTrue($"Error creating settlement account {request.AccountNumber}");

                await Retry.ForEventually(async () => {
                    Result<SettlementAccountResponse> accountResult =
                        await this.TestingContext.DockerHelper.AgencyBankingClient.GetSettlementAccountByNumber(request.AccountNumber, CancellationToken.None);
                    accountResult.IsSuccess().ShouldBeTrue(accountResult.GetErrorMessage());
                    AgencyBankingAssertions.VerifySettlementAccount(accountResult.Value.ShouldBeOfType<Success<SettlementAccountResponse>>().Value, request);
                });
            }
        }

        #endregion

        #region Others

        /// <summary>
        /// The application version
        /// </summary>
        private const String ApplicationVersion = "1.0.5";

        #endregion
    }
}
[ExcludeFromCodeCoverage]
public record Merchant(string Id, string Name, int numberOfEventsProcessed, decimal balance);

[ExcludeFromCodeCoverage]
public record MerchantBalanceProjectionState1(Merchant merchant);
