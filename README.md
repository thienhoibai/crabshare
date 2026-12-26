<a id="readme-top"></a>

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/banner-dark.svg">
  <img src="docs/assets/banner-light.svg" alt="CrabShare: Fund it. Farm it. Trace it. Settle it." width="100%">
</picture>

**English** · [Tiếng Việt](README.vi.md)

<h3>Fund a batch of crabs, watch every box, share the real revenue.</h3>

<p>
  <a href="https://crabshare.vercel.app"><img src="https://img.shields.io/badge/demo-live-F58D54?style=flat-square" alt="Demo"></a>
  <a href="https://github.com/thienhoibai/crabshare/actions/workflows/ci.yml"><img src="https://github.com/thienhoibai/crabshare/actions/workflows/ci.yml/badge.svg?branch=develop" alt="CI"></a>
  <a href="https://github.com/thienhoibai/crabshare/actions/workflows/deploy-web.yml"><img src="https://github.com/thienhoibai/crabshare/actions/workflows/deploy-web.yml/badge.svg?branch=main" alt="Deploy web"></a>
</p>

[**Live demo**](https://crabshare.vercel.app) · [**3D digital twin**](https://crabshare-twin.vercel.app/) · [**Docs**](docs/README.md)

</div>

<a href="https://crabshare.vercel.app"><img src="docs/assets/screenshots/landing.jpg" alt="CrabShare home page" width="100%"></a>

CrabShare brings crab farmers, investors and business buyers together around one batch of crabs. Each crab lives in its own numbered box, every cost and photo is on record, and profit is shared only from money buyers have actually paid.

## What it does

<table>
  <tr>
    <td width="33%" valign="top"><strong>Fund a batch</strong><br>Costs are locked first. Investors then pay and sign online.</td>
    <td width="33%" valign="top"><strong>Farm box by box</strong><br>One crab, one box, with daily logs and photo evidence.</td>
    <td width="33%" valign="top"><strong>Grade with AI</strong><br>The station weighs and measures. A QC inspector decides.</td>
  </tr>
  <tr>
    <td width="33%" valign="top"><strong>Trace every crab</strong><br>A public page shows where each crab came from.</td>
    <td width="33%" valign="top"><strong>Sell to businesses</strong><br>Buyers pre-order, pay a deposit and take delivery in stages.</td>
    <td width="33%" valign="top"><strong>Settle to the đồng</strong><br>Only collected revenue is split. Losses stop at the capital put in.</td>
  </tr>
</table>

## Who uses it

<table>
  <tr>
    <td width="50%" valign="top"><img src="docs/assets/screenshots/investor-portfolio.png" alt="Investor portfolio"><br><strong>Investor</strong><br>Picks a batch, puts in capital and follows it to payout.</td>
    <td width="50%" valign="top"><img src="docs/assets/screenshots/operator-dashboard.png" alt="Farmer dashboard"><br><strong>Farmer</strong><br>Runs the boxes, daily logs and alerts.</td>
  </tr>
  <tr>
    <td width="50%" valign="top"><img src="docs/assets/screenshots/qc-grading.png" alt="QC grading review"><br><strong>QC inspector</strong><br>Checks crabs on arrival and confirms each grade.</td>
    <td width="50%" valign="top"><img src="docs/assets/screenshots/customer-orders.png" alt="Customer orders"><br><strong>Business buyer</strong><br>Orders crabs, pays the deposit and accepts each delivery.</td>
  </tr>
  <tr>
    <td width="50%" valign="top"><img src="docs/assets/screenshots/admin-console.png" alt="Admin console"><br><strong>Admin</strong><br>Approves batches, partners and payouts.</td>
    <td width="50%" valign="top"><div align="center"><img src="docs/assets/screenshots/mobile-landing.png" alt="CrabShare on a phone" width="29%"></div><strong>On the go</strong><br>The website fits any phone, and there is an Android app.</td>
  </tr>
</table>

<details>
<summary><strong>Demo accounts</strong></summary>
<br>

Password for all of them: `CrabShare@2026`. This is shared demo data, so please don't change it.

| Role | Email |
|---|---|
| Investor | `investor1@crabshare.local` |
| Farmer | `operator@crabshare.local` |
| QC inspector | `qc1@crabshare.local` |
| Business buyer | `customer@crabshare.local` |
| Admin | `admin@crabshare.local` |

</details>

## On the farm

<table>
  <tr>
    <td width="50%" valign="top"><img src="docs/assets/devices/weighing-station.jpg" alt="3D model of the GradeAI weighing station"><br><strong>GradeAI weighing station</strong><br>Weighs a crab, photographs it and suggests a size and grade.</td>
    <td width="50%" valign="top"><img src="docs/assets/devices/rail-camera.jpg" alt="3D model of the rail camera scanning a rack of crab boxes"><br><strong>Rail camera</strong><br>Runs along the rack and photographs each box, on schedule or on command from the web.</td>
  </tr>
</table>

Both pictures are 3D models. Turn them around and run them in the [digital twin](https://crabshare-twin.vercel.app/).

## Technology

<p align="center">
  <img src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 10">
  <img src="https://img.shields.io/badge/React-19-149ECA?style=flat-square&logo=react&logoColor=white" alt="React 19">
  <img src="https://img.shields.io/badge/TypeScript-5.8-3178C6?style=flat-square&logo=typescript&logoColor=white" alt="TypeScript 5.8">
  <img src="https://img.shields.io/badge/Vite-6-646CFF?style=flat-square&logo=vite&logoColor=white" alt="Vite 6">
  <img src="https://img.shields.io/badge/Tailwind-4-06B6D4?style=flat-square&logo=tailwindcss&logoColor=white" alt="Tailwind 4">
  <img src="https://img.shields.io/badge/Flutter-3.47-02569B?style=flat-square&logo=flutter&logoColor=white" alt="Flutter 3.47">
  <img src="https://img.shields.io/badge/Azure_SQL-database-CC2927?style=flat-square" alt="Azure SQL">
  <img src="https://img.shields.io/badge/Vercel-web-000000?style=flat-square&logo=vercel&logoColor=white" alt="Vercel">
  <img src="https://img.shields.io/badge/Raspberry_Pi-3B%2B-C51A4A?style=flat-square&logo=raspberrypi&logoColor=white" alt="Raspberry Pi">
</p>

### System architecture

<img src="docs/assets/architecture/crabshare-architecture.png" alt="CrabShare system architecture: web and mobile clients, ASP.NET Core API and Azure SQL on Microsoft Azure, external services, weighing station and rail camera" width="100%">

<sub>The live demo uses the VNPay sandbox. eKYC, digital signing and tax lookup are simulated.</sub>

### CI/CD and deployment

<img src="docs/assets/architecture/crabshare-cicd.png" alt="CrabShare CI/CD and deployment: GitHub Actions workflows for CI, web, API and mobile release" width="100%">

## Team

<table align="center">
  <tr>
    <td align="center" width="25%">
      <a href="https://github.com/thienhoibai"><img src="https://github.com/thienhoibai.png?size=160" width="80" height="80" alt="Nguyễn Đạo Thiện"><br><strong>Nguyễn Đạo Thiện</strong></a><br>
      <sub>Funding · Payments · Settlement</sub>
    </td>
    <td align="center" width="25%">
      <a href="https://github.com/zienk"><img src="https://github.com/zienk.png?size=160" width="80" height="80" alt="Nguyễn Ngọc Viên"><br><strong>Nguyễn Ngọc Viên</strong></a><br>
      <sub>Farm ops · Production · Traceability</sub>
    </td>
    <td align="center" width="25%">
      <a href="https://github.com/hieunhann"><img src="https://github.com/hieunhann.png?size=160" width="80" height="80" alt="Tạ Hiểu Nhân"><br><strong>Tạ Hiểu Nhân</strong></a><br>
      <sub>Commerce · Orders · QA</sub>
    </td>
    <td align="center" width="25%">
      <a href="https://github.com/rakkiu"><img src="https://github.com/rakkiu.png?size=160" width="80" height="80" alt="Võ Tuấn Khôi"><br><strong>Võ Tuấn Khôi</strong></a><br>
      <sub>Identity · Evidence · Mobile · DevOps</sub>
    </td>
  </tr>
</table>

<div align="center">

**Run or explore the code:** [Backend](backend/README.md) · [Web](web/README.md) · [Mobile](mobile/README.md) · [Database](database/README.md) · [AI model](ml/README.md) · [All docs](docs/README.md)

<sub>© 2026 CrabShare. All rights reserved. Not released under an open-source license. Built in Việt Nam 🦀</sub><br>
<a href="#readme-top">Back to top</a>

</div>
