(*
Copyright 2021-2026 Dave Curylo

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
*)
module BuilderTests

open System.Collections.Generic
open System.IO
open System.IO.Compression
open Expecto
open TestShared
open FsCloudInit
open FsCloudInit.Builders

[<Tests>]
let tests =
    testList
        "cloud-config generation"
        [ test "Install packages by name" {
              cloudConfig {
                  package_upgrade true
                  add_packages [ "httpd" ]
              }
              |> Writer.write
              |> matchExpectedAt "package-install.yaml"
          }
          test "Embed file builder" {
              cloudConfig {
                  write_files
                      [ writeFile {
                            path "/var/lib/data/hello"
                            content "hello world"
                        } ]
              }
              |> Writer.write
              |> matchExpectedAt "file-embedding.yaml"
          }
          test "Embed gzipped file builder" {
              let yaml =
                  cloudConfig {
                      write_files
                          [ writeFile {
                                path "/var/lib/data/hello"
                                gzip_data "hello world"
                            } ]
                  }
                  |> Writer.write

              let data =
                  YamlDotNet.Serialization.Deserializer().Deserialize<Dictionary<string, ResizeArray<Dictionary<string, string>>>>(yaml)

              let content = data["write_files"].[0]["content"]
              let gzContent = content |> System.Convert.FromBase64String
              use uncompressed = new MemoryStream()

              using (new GZipStream(new MemoryStream(gzContent), CompressionMode.Decompress)) (fun gz ->
                  gz.CopyTo uncompressed)

              let helloWorld = uncompressed.ToArray() |> System.Text.Encoding.UTF8.GetString
              Expect.equal helloWorld "hello world" "Unzipped data didn't match"
          }
          test "Embed readonly file builder" {
              cloudConfig {
                  write_files
                      [ writeFile {
                            path "/var/lib/data/hello"
                            content "hello world"
                            owner "azureuser:azureuser"
                            permissions "400"
                        } ]
              }
              |> Writer.write
              |> matchExpectedAt "file-embedding-readonly.yaml"
          }
          test "Embed file with defer builder" {
              cloudConfig {
                  write_files
                      [ writeFile {
                            path "/var/lib/data/hello"
                            content "hello world"
                            owner "azureuser:azureuser"
                            defer true
                        } ]
              }
              |> Writer.write
              |> matchExpectedAt "file-embedding-defer.yaml"
          }
          testAsync "Install dotnet with aptSource builders" {
              let! aptSourceRes =
                  http.GetAsync "https://packages.microsoft.com/config/ubuntu/20.04/prod.list"
                  |> Async.AwaitTask

              let! aptSourceVal = aptSourceRes.Content.ReadAsStringAsync() |> Async.AwaitTask

              let! gpgKeyRes =
                  http.GetAsync "https://packages.microsoft.com/keys/microsoft.asc"
                  |> Async.AwaitTask

              let! gpgKey = gpgKeyRes.Content.ReadAsStringAsync() |> Async.AwaitTask

              cloudConfig {
                  add_apt_sources
                      [ aptSource {
                            name "microsoft-prod"
                            key gpgKey
                            source aptSourceVal
                        } ]

                  package_update true

                  add_packages
                      [ Package "apt-transport-https"
                        PackageVersion(PackageName = "dotnet-sdk-8.0", PackageVersion = "8.0.101-1") ]
              }
              |> Writer.write
              |> matchExpectedAt "package-specific.yaml"
          }
          test "Add yum repository with builder" {
              cloudConfig {
                  add_yum_repos [
                      yumRepo {
                          name "my-custom-repo"
                          repo_name "Extra Packages for Enterprise Linux 5 - Testing"
                          baseurl "http://download.fedoraproject.org/pub/epel/testing/5/$basearch"
                          enabled true
                          failovermethod "priority"
                          gpgcheck true
                          gpgkey "file:///etc/pki/rpm-gpg/RPM-GPG-KEY-EPEL"
                          metadata_expire 3600
                          sslverify false
                      }
                  ]
              }
              |> Writer.write
              |> matchExpectedAt "yum-repos.yaml"
          }
          test "Set hostname fields with builder" {
              cloudConfig {
                  hostname "myhost"
                  fqdn "myhost.example.com"
                  prefer_fqdn_over_hostname true
                  preserve_hostname false
                  create_hostname_file true
              }
              |> Writer.write
              |> matchExpectedAt "hostname-builder.yaml"
          }
          test "Final message with cloudConfig builder" {
              cloudConfig { final_message "#### Cloud-init is done! ####" }
              |> Writer.write
              |> matchExpectedAt "final-message.yaml"
          }
          test "Set power state to reboot" {
              cloudConfig { 
                  power_state (
                      powerState {
                          mode PowerState.Mode.Reboot
                          message "Done with installation. Rebooting now."
                      }
                  )
              }
              |> Writer.write
              |> matchExpectedAt "power-state.yaml"
          }
          test "Run commands with cloudConfig builder" {
              cloudConfig {
                  run_commands
                      [ [ "ls"; "-l"; "/" ]
                        [ "sh"; "-c"; "date >> whatsthetime.txt && cat whatsthetime.txt" ]
                        "apt update".Split null ]
              }
              |> Writer.write
              |> matchExpectedAt "run-command.yaml"
          }
          test "Create users" {
              cloudConfig {
                  users [
                      user {
                          name "itme"
                          gecos "My Account"
                          ssh_import_github_id "mygithubusername"
                          groups [ "sudo" ]
                          sudo Sudo.AllPermsNoPasswd
                      }
                  ]
              }
              |> Writer.write
              |> matchExpectedAt "users.yaml"
          }
          test "Ubuntu Pro" {
              cloudConfig {
                  attach_ubuntu_pro (
                      ubuntuPro {
                          token "dummy-token-not-a-real-ubuntu-pro-token"
                          enable [
                              UbuntuPro.Services.FipsPreview
                              UbuntuPro.Services.EsmApps
                              UbuntuPro.Services.EsmInfra
                          ]
                      }
                  )
              }
              |> Writer.write
              |> matchExpectedAt "ubuntu-pro.yaml"
          }
          test "Ubuntu Pro - FIPS" {
              cloudConfig {
                  attach_ubuntu_pro (
                      ubuntuPro {
                          token "dummy-token-not-a-real-ubuntu-pro-token"
                          enable [
                              UbuntuPro.Services.FipsPreview
                              UbuntuPro.Services.EsmApps
                              UbuntuPro.Services.EsmInfra
                          ]
                      }
                  )
                  power_state (
                      powerState {
                          mode PowerState.Mode.Reboot
                          message "Rebooting to enable FIPS kernel."
                      }
                    )
              }
              |> Writer.write
              |> matchExpectedAt "ubuntu-fips.yaml"
          }
          test "Snap with command list" {
              cloudConfig {
                  snap (
                      snapConfig {
                          add_commands [
                              [ "install"; "vlc" ]
                              [ "install"; "hello-world" ]
                          ]
                      }
                  )
              }
              |> Writer.write
              |> matchExpectedAt "snap-basic.yaml"
          }
          test "Snap with string commands" {
              cloudConfig {
                  snap (
                      snapConfig {
                          add_commands [
                              "snap install vlc"
                              "snap refresh"
                          ]
                      }
                  )
              }
              |> Writer.write
              |> matchExpectedAt "snap-with-strings.yaml"
          }
          test "Snap with assertions and commands" {
              cloudConfig {
                  snap (
                      snapConfig {
                          add_assertions [
                              "signed_assertion_blob_1"
                              "signed_assertion_blob_2"
                          ]
                          add_commands [
                              [ "install"; "canonical-livepatch" ]
                          ]
                      }
                  )
              }
              |> Writer.write
              |> matchExpectedAt "snap-with-assertions.yaml"
          }
          test "Regression: user booleans defaulting to true are serialized, not dropped" {
              // Serialization.defaultIfTrue previously had inverted branches, which
              // turned every true into false; OmitDefaults then dropped the field
              // entirely. User.LockPasswd and User.CreateGroups default to true.
              let yaml =
                  cloudConfig {
                      users [
                          user {
                              name "itme"
                          }
                      ]
                  }
                  |> Writer.write

              Expect.stringContains yaml "lock_passwd: true" "lock_passwd: true was missing from generated config"
              Expect.stringContains yaml "create_groups: true" "create_groups: true was missing from generated config"
          }
          test "Regression: PowerOff mode is a valid cloud-init value" {
              // The literal was previously "powerooff", which cloud-init rejects.
              Expect.equal PowerState.Mode.PowerOff "poweroff" "PowerState.Mode.PowerOff is not a valid cloud-init power state"
          } ]
